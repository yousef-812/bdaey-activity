using System.Globalization;
using System.Text.Json;
using Bdaey.Api.Identity;
using Bdaey.Api.Tenancy;
using Npgsql;

namespace Bdaey.Api.Catalog;

/// <summary>One row that could not be imported, and why.</summary>
public sealed record ImportRowError(int Row, string Error);

/// <summary>What an import did, or would do when it was a dry run.</summary>
public sealed record ImportResult(
    Guid JobId,
    string Status,
    int Rows,
    int ProductsCreated,
    int ProductsUpdated,
    int VariantsCreated,
    int VariantsUpdated,
    List<ImportRowError> Errors);

/// <summary>
/// The product import: one CSV, one row per variant, all of it or none of it.
///
/// The file is read whole and checked whole before anything is written, so a bad row on
/// line 4,999 cannot leave 4,998 products behind. Every failure is reported with the line
/// it came from. A dry run does the same work and writes nothing but the job row.
///
/// Re-importing the same file is safe: a product is found by its slug and a variant by its
/// SKU, so the second import updates what the first created instead of duplicating it.
/// </summary>
public sealed class ProductImporter
{
    /// <summary>The columns the file must have.</summary>
    public static readonly string[] RequiredColumns = ["sku", "product_slug", "product_name_ar", "price"];

    /// <summary>Every column this build reads.</summary>
    public static readonly string[] Columns =
    [
        "sku", "product_slug", "product_name_ar", "product_name_en", "category_slug", "status",
        "price", "compare_at_price", "barcode", "is_active",
        "option1_name", "option1_value", "option2_name", "option2_value",
        "option3_name", "option3_value", "cost",
    ];

    private readonly TenantSession _session;
    private readonly TenantDb _db;

    public ProductImporter(TenantSession session, TenantDb db)
    {
        _session = session;
        _db = db;
    }

    /// <summary>The template a shop downloads: the header, and two rows that show the shape.</summary>
    public static string Template()
    {
        var builder = new System.Text.StringBuilder();
        builder.AppendLine(string.Join(",", Columns.Select(Csv.Escape)));
        builder.AppendLine(string.Join(",", new[]
        {
            "TEE-BLK-M", "classic-tee", "تيشيرت كلاسيك", "Classic Tee", "clothing", "draft",
            "250.00", "300.00", "2000000000015", "true",
            "المقاس", "M", "اللون", "أسود", "", "", "150.00",
        }.Select(Csv.Escape)));
        builder.AppendLine(string.Join(",", new[]
        {
            "TEE-BLK-L", "classic-tee", "تيشيرت كلاسيك", "Classic Tee", "clothing", "draft",
            "250.00", "300.00", "2000000000022", "true",
            "المقاس", "L", "اللون", "أسود", "", "", "150.00",
        }.Select(Csv.Escape)));
        return builder.ToString();
    }

    public Task<CatalogWriteResult<ImportResult>> ImportAsync(
        byte[] file,
        bool dryRun,
        Guid actorUserId,
        bool includeCost,
        CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                var plan = ImportPlan.Build(file, includeCost);
                if (plan.Fatal is not null)
                {
                    var failedJob = await RecordJobAsync(connection, transaction, "failed", plan.Rows, plan.Errors, actorUserId, ct);
                    return CatalogWriteResult<ImportResult>.Rejected($"{plan.Fatal} (job {failedJob})");
                }

                if (plan.Errors.Count > 0)
                {
                    var jobId = await RecordJobAsync(connection, transaction, "failed", plan.Rows, plan.Errors, actorUserId, ct);
                    return CatalogWriteResult<ImportResult>.Rejected(
                        $"{plan.Errors.Count} row(s) could not be imported; nothing was written (job {jobId})");
                }

                var counts = await ClassifyAsync(connection, transaction, plan, ct);

                if (dryRun)
                {
                    var jobId = await RecordJobAsync(connection, transaction, "dry_run", plan.Rows, [], actorUserId, ct);
                    return CatalogWriteResult<ImportResult>.Ok(new ImportResult(
                        jobId, "dry_run", plan.Rows, counts.ProductsCreated, counts.ProductsUpdated,
                        counts.VariantsCreated, counts.VariantsUpdated, []));
                }

                var applied = await ApplyAsync(connection, transaction, plan, includeCost, ct);
                if (applied is not null)
                {
                    var jobId = await RecordJobAsync(connection, transaction, "failed", plan.Rows, applied, actorUserId, ct);
                    return CatalogWriteResult<ImportResult>.Rejected(
                        $"the file could not be applied; nothing was written (job {jobId})");
                }

                var appliedJob = await RecordJobAsync(connection, transaction, "applied", plan.Rows, [], actorUserId, ct);

                await using (var audit = connection.CreateCommand())
                {
                    audit.Transaction = transaction;
                    audit.CommandText = """
                        insert into audit_logs (tenant_id, actor_user_id, action, target_type, target_id, details)
                        values (@tenantId, @actorUserId, 'catalog.products_imported', 'product', null, @details::jsonb)
                        """;
                    audit.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    audit.Parameters.AddWithValue("@actorUserId", actorUserId);
                    audit.Parameters.AddWithValue("@details", JsonSerializer.Serialize(new
                    {
                        rows = plan.Rows,
                        productsCreated = counts.ProductsCreated,
                        productsUpdated = counts.ProductsUpdated,
                        variantsCreated = counts.VariantsCreated,
                        variantsUpdated = counts.VariantsUpdated,
                    }));
                    await audit.ExecuteNonQueryAsync(ct);
                }

                return CatalogWriteResult<ImportResult>.Ok(new ImportResult(
                    appliedJob, "applied", plan.Rows, counts.ProductsCreated, counts.ProductsUpdated,
                    counts.VariantsCreated, counts.VariantsUpdated, []));
            },
            cancellationToken);

    private async Task<List<ImportRowError>?> ApplyAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ImportPlan plan,
        bool includeCost,
        CancellationToken cancellationToken)
    {
        var errors = new List<ImportRowError>();

        foreach (var product in plan.Products)
        {
            Guid productId;
            Guid? categoryId = null;
            if (product.CategorySlug is not null)
            {
                await using var category = connection.CreateCommand();
                category.Transaction = transaction;
                category.CommandText = "select id from categories where tenant_id = @tenantId and slug = @slug";
                category.Parameters.AddWithValue("@tenantId", _session.TenantId);
                category.Parameters.AddWithValue("@slug", product.CategorySlug);
                categoryId = await category.ExecuteScalarAsync(cancellationToken) as Guid?;
                if (categoryId is null)
                {
                    errors.Add(new ImportRowError(product.FirstLine, $"no category with the slug '{product.CategorySlug}'"));
                    continue;
                }
            }

            await using (var existing = connection.CreateCommand())
            {
                existing.Transaction = transaction;
                existing.CommandText = "select id from products where tenant_id = @tenantId and slug = @slug for update";
                existing.Parameters.AddWithValue("@tenantId", _session.TenantId);
                existing.Parameters.AddWithValue("@slug", product.Slug);
                var found = await existing.ExecuteScalarAsync(cancellationToken);
                productId = found as Guid? ?? Guid.NewGuid();
                product.Existed = found is not null;
            }

            if (product.Existed)
            {
                await using var update = connection.CreateCommand();
                update.Transaction = transaction;
                update.CommandText = """
                    update products
                    set name_ar = @nameAr, name_en = @nameEn, status = @status, category_id = @categoryId,
                        version = version + 1, updated_at = now()
                    where tenant_id = @tenantId and id = @id
                    """;
                update.Parameters.AddWithValue("@tenantId", _session.TenantId);
                update.Parameters.AddWithValue("@id", productId);
                update.Parameters.AddWithValue("@nameAr", product.NameAr);
                update.Parameters.AddWithValue("@nameEn", (object?)product.NameEn ?? DBNull.Value);
                update.Parameters.AddWithValue("@status", product.Status);
                update.Parameters.AddWithValue("@categoryId", (object?)categoryId ?? DBNull.Value);
                await update.ExecuteNonQueryAsync(cancellationToken);
            }
            else
            {
                await using var insert = connection.CreateCommand();
                insert.Transaction = transaction;
                insert.CommandText = """
                    insert into products (tenant_id, id, category_id, name_ar, name_en, slug, status)
                    values (@tenantId, @id, @categoryId, @nameAr, @nameEn, @slug, @status)
                    """;
                insert.Parameters.AddWithValue("@tenantId", _session.TenantId);
                insert.Parameters.AddWithValue("@id", productId);
                insert.Parameters.AddWithValue("@categoryId", (object?)categoryId ?? DBNull.Value);
                insert.Parameters.AddWithValue("@nameAr", product.NameAr);
                insert.Parameters.AddWithValue("@nameEn", (object?)product.NameEn ?? DBNull.Value);
                insert.Parameters.AddWithValue("@slug", product.Slug);
                insert.Parameters.AddWithValue("@status", product.Status);
                await insert.ExecuteNonQueryAsync(cancellationToken);
            }

            var valueIds = await EnsureOptionsAsync(connection, transaction, productId, product, cancellationToken);

            foreach (var row in product.Rows)
            {
                Guid variantId;
                var existed = false;
                await using (var existing = connection.CreateCommand())
                {
                    existing.Transaction = transaction;
                    existing.CommandText = """
                        select id, product_id from variants
                        where tenant_id = @tenantId and sku = @sku
                        for update
                        """;
                    existing.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    existing.Parameters.AddWithValue("@sku", row.Sku);
                    await using var reader = await existing.ExecuteReaderAsync(cancellationToken);
                    if (await reader.ReadAsync(cancellationToken))
                    {
                        existed = true;
                        variantId = reader.GetGuid(0);
                        if (reader.GetGuid(1) != productId)
                        {
                            errors.Add(new ImportRowError(row.Line, $"the sku '{row.Sku}' already belongs to another product"));
                            continue;
                        }
                    }
                    else
                    {
                        variantId = Guid.NewGuid();
                    }
                }

                if (existed)
                {
                    await using var update = connection.CreateCommand();
                    update.Transaction = transaction;
                    update.CommandText = """
                        update variants
                        set price = @price, compare_at_price = @compareAtPrice, barcode = @barcode, is_active = @isActive
                        where tenant_id = @tenantId and id = @id
                        """;
                    update.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    update.Parameters.AddWithValue("@id", variantId);
                    update.Parameters.AddWithValue("@price", row.Price);
                    update.Parameters.AddWithValue("@compareAtPrice", (object?)row.CompareAtPrice ?? DBNull.Value);
                    update.Parameters.AddWithValue("@barcode", (object?)row.Barcode ?? DBNull.Value);
                    update.Parameters.AddWithValue("@isActive", row.IsActive);
                    await update.ExecuteNonQueryAsync(cancellationToken);

                    await using var clear = connection.CreateCommand();
                    clear.Transaction = transaction;
                    clear.CommandText = "delete from variant_option_values where tenant_id = @tenantId and variant_id = @id";
                    clear.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    clear.Parameters.AddWithValue("@id", variantId);
                    await clear.ExecuteNonQueryAsync(cancellationToken);
                }
                else
                {
                    await using var insert = connection.CreateCommand();
                    insert.Transaction = transaction;
                    insert.CommandText = """
                        insert into variants (tenant_id, id, product_id, sku, barcode, price, compare_at_price, is_active)
                        values (@tenantId, @id, @productId, @sku, @barcode, @price, @compareAtPrice, @isActive)
                        """;
                    insert.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    insert.Parameters.AddWithValue("@id", variantId);
                    insert.Parameters.AddWithValue("@productId", productId);
                    insert.Parameters.AddWithValue("@sku", row.Sku);
                    insert.Parameters.AddWithValue("@barcode", (object?)row.Barcode ?? DBNull.Value);
                    insert.Parameters.AddWithValue("@price", row.Price);
                    insert.Parameters.AddWithValue("@compareAtPrice", (object?)row.CompareAtPrice ?? DBNull.Value);
                    insert.Parameters.AddWithValue("@isActive", row.IsActive);
                    await insert.ExecuteNonQueryAsync(cancellationToken);
                }

                foreach (var valueId in row.ValueIds.Select(key => valueIds[key]))
                {
                    await using var link = connection.CreateCommand();
                    link.Transaction = transaction;
                    link.CommandText = """
                        insert into variant_option_values (tenant_id, variant_id, option_value_id)
                        values (@tenantId, @variantId, @optionValueId)
                        on conflict do nothing
                        """;
                    link.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    link.Parameters.AddWithValue("@variantId", variantId);
                    link.Parameters.AddWithValue("@optionValueId", valueId);
                    await link.ExecuteNonQueryAsync(cancellationToken);
                }

                // The combination has to be free on this product: the import is another way of
                // saying what a variant sells, so it answers to the same rule as the API. A row
                // that clashes is undone here, links and all, and reported with its line.
                var combinationProblem = await ProductStore.CheckCombinationAsync(
                    connection, transaction, _session.TenantId, productId,
                    row.ValueIds.Select(key => valueIds[key]).ToList(), variantId, cancellationToken);
                if (combinationProblem is not null)
                {
                    await using (var undo = connection.CreateCommand())
                    {
                        undo.Transaction = transaction;
                        undo.CommandText = "delete from variant_option_values where tenant_id = @tenantId and variant_id = @id";
                        undo.Parameters.AddWithValue("@tenantId", _session.TenantId);
                        undo.Parameters.AddWithValue("@id", variantId);
                        await undo.ExecuteNonQueryAsync(cancellationToken);
                    }

                    errors.Add(new ImportRowError(row.Line, combinationProblem));
                    continue;
                }

                if (row.Cost is { } cost && includeCost)
                {
                    await using var costCommand = connection.CreateCommand();
                    costCommand.Transaction = transaction;
                    costCommand.CommandText = """
                        insert into variant_costs (tenant_id, variant_id, cost)
                        values (@tenantId, @variantId, @cost)
                        on conflict (tenant_id, variant_id) do update set cost = excluded.cost
                        """;
                    costCommand.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    costCommand.Parameters.AddWithValue("@variantId", variantId);
                    costCommand.Parameters.AddWithValue("@cost", cost);
                    await costCommand.ExecuteNonQueryAsync(cancellationToken);
                }
            }

            // The same rule the API enforces, applied once the file has been written: an
            // active product has to be sellable.
            await using var sellable = connection.CreateCommand();
            sellable.Transaction = transaction;
            sellable.CommandText = """
                select exists (
                    select 1 from variants
                    where tenant_id = @tenantId and product_id = @productId and is_active and price > 0)
                """;
            sellable.Parameters.AddWithValue("@tenantId", _session.TenantId);
            sellable.Parameters.AddWithValue("@productId", productId);
            if (product.Status == ProductStatus.Active && !(bool)(await sellable.ExecuteScalarAsync(cancellationToken))!)
            {
                errors.Add(new ImportRowError(product.FirstLine,
                    $"the product '{product.Slug}' is active but has no active variant with a price above zero"));
            }
        }

        return errors.Count == 0 ? null : errors;
    }

    /// <summary>
    /// Creates the product's options and values if they are not there, and returns the id of
    /// every (option name, value) pair the file used.
    /// </summary>
    private async Task<Dictionary<(string Option, string Value), Guid>> EnsureOptionsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid productId,
        ProductPlan product,
        CancellationToken cancellationToken)
    {
        var ids = new Dictionary<(string Option, string Value), Guid>();

        for (var index = 0; index < product.OptionNames.Count; index++)
        {
            var name = product.OptionNames[index];
            Guid optionId;
            await using (var find = connection.CreateCommand())
            {
                find.Transaction = transaction;
                find.CommandText = """
                    select id from product_options
                    where tenant_id = @tenantId and product_id = @productId and lower(name) = lower(@name)
                    """;
                find.Parameters.AddWithValue("@tenantId", _session.TenantId);
                find.Parameters.AddWithValue("@productId", productId);
                find.Parameters.AddWithValue("@name", name);
                optionId = await find.ExecuteScalarAsync(cancellationToken) as Guid? ?? Guid.NewGuid();
            }

            await using (var insert = connection.CreateCommand())
            {
                insert.Transaction = transaction;
                insert.CommandText = """
                    insert into product_options (tenant_id, id, product_id, name, sort)
                    values (@tenantId, @id, @productId, @name, @sort)
                    on conflict (tenant_id, product_id, name) do nothing
                    """;
                insert.Parameters.AddWithValue("@tenantId", _session.TenantId);
                insert.Parameters.AddWithValue("@id", optionId);
                insert.Parameters.AddWithValue("@productId", productId);
                insert.Parameters.AddWithValue("@name", name);
                insert.Parameters.AddWithValue("@sort", index);
                await insert.ExecuteNonQueryAsync(cancellationToken);
            }

            foreach (var value in product.OptionValues[name])
            {
                Guid valueId;
                await using (var find = connection.CreateCommand())
                {
                    find.Transaction = transaction;
                    find.CommandText = """
                        select id from product_option_values
                        where tenant_id = @tenantId and option_id = @optionId and lower(value) = lower(@value)
                        """;
                    find.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    find.Parameters.AddWithValue("@optionId", optionId);
                    find.Parameters.AddWithValue("@value", value);
                    valueId = await find.ExecuteScalarAsync(cancellationToken) as Guid? ?? Guid.NewGuid();
                }

                await using (var insert = connection.CreateCommand())
                {
                    insert.Transaction = transaction;
                    insert.CommandText = """
                        insert into product_option_values (tenant_id, id, option_id, value, sort)
                        values (@tenantId, @id, @optionId, @value, @sort)
                        on conflict (tenant_id, option_id, value) do nothing
                        """;
                    insert.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    insert.Parameters.AddWithValue("@id", valueId);
                    insert.Parameters.AddWithValue("@optionId", optionId);
                    insert.Parameters.AddWithValue("@value", value);
                    insert.Parameters.AddWithValue("@sort", product.OptionValues[name].IndexOf(value));
                    await insert.ExecuteNonQueryAsync(cancellationToken);
                }

                ids[(name, value)] = valueId;
            }
        }

        return ids;
    }

    /// <summary>
    /// What the file would change: which slugs and SKUs already exist. It runs for a dry run
    /// too, so the report says "3 new products" rather than "3 products".
    /// </summary>
    private async Task<ImportCounts> ClassifyAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ImportPlan plan,
        CancellationToken cancellationToken)
    {
        var existingSlugs = new HashSet<string>(StringComparer.Ordinal);
        var existingSkus = new HashSet<string>(StringComparer.Ordinal);

        await using (var slugs = connection.CreateCommand())
        {
            slugs.Transaction = transaction;
            slugs.CommandText = """
                select slug from products where tenant_id = @tenantId and slug = any(@slugs)
                """;
            slugs.Parameters.AddWithValue("@tenantId", _session.TenantId);
            slugs.Parameters.AddWithValue("@slugs", plan.Products.Select(product => product.Slug).ToArray());
            await using var reader = await slugs.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                existingSlugs.Add(reader.GetString(0));
            }
        }

        await using (var skus = connection.CreateCommand())
        {
            skus.Transaction = transaction;
            skus.CommandText = """
                select sku from variants where tenant_id = @tenantId and sku = any(@skus)
                """;
            skus.Parameters.AddWithValue("@tenantId", _session.TenantId);
            skus.Parameters.AddWithValue("@skus", plan.Products.SelectMany(product => product.Rows).Select(row => row.Sku).ToArray());
            await using var reader = await skus.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                existingSkus.Add(reader.GetString(0));
            }
        }

        var allRows = plan.Products.SelectMany(product => product.Rows).ToList();
        return new ImportCounts(
            plan.Products.Count(product => !existingSlugs.Contains(product.Slug)),
            plan.Products.Count(product => existingSlugs.Contains(product.Slug)),
            allRows.Count(row => !existingSkus.Contains(row.Sku)),
            allRows.Count(row => existingSkus.Contains(row.Sku)));
    }

    private async Task<Guid> RecordJobAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string status,
        int rows,
        List<ImportRowError> errors,
        Guid actorUserId,
        CancellationToken cancellationToken)
    {
        var jobId = Guid.NewGuid();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            insert into import_jobs (tenant_id, id, status, rows, errors, created_by)
            values (@tenantId, @id, @status, @rows, @errors::jsonb, @createdBy)
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@id", jobId);
        command.Parameters.AddWithValue("@status", status);
        command.Parameters.AddWithValue("@rows", rows);
        command.Parameters.AddWithValue("@errors", JsonSerializer.Serialize(errors));
        command.Parameters.AddWithValue("@createdBy", actorUserId);
        await command.ExecuteNonQueryAsync(cancellationToken);
        return jobId;
    }
}

/// <summary>How many of each thing a file would create, and how many it would update.</summary>
public sealed record ImportCounts(int ProductsCreated, int ProductsUpdated, int VariantsCreated, int VariantsUpdated);

/// <summary>One product's rows from the file, with its options in the order they appeared.</summary>
public sealed class ProductPlan
{
    public required string Slug { get; init; }

    public required string NameAr { get; set; }

    public string? NameEn { get; set; }

    public string? CategorySlug { get; set; }

    public string Status { get; set; } = ProductStatus.Draft;

    public required int FirstLine { get; init; }

    public List<string> OptionNames { get; } = [];

    public Dictionary<string, List<string>> OptionValues { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<VariantPlan> Rows { get; } = [];

    public bool Existed { get; set; }
}

/// <summary>One variant row, already checked.</summary>
public sealed class VariantPlan
{
    public required int Line { get; init; }

    public required string Sku { get; init; }

    public required decimal Price { get; init; }

    public decimal? CompareAtPrice { get; init; }

    public string? Barcode { get; init; }

    public bool IsActive { get; init; } = true;

    public decimal? Cost { get; init; }

    public List<(string Option, string Value)> ValueIds { get; init; } = [];
}

/// <summary>The file, read and checked, before anything is written.</summary>
public sealed class ImportPlan
{
    public List<ProductPlan> Products { get; } = [];

    public List<ImportRowError> Errors { get; } = [];

    public int Rows { get; private set; }

    public string? Fatal { get; private set; }


    public static ImportPlan Build(byte[] file, bool includeCost)
    {
        var plan = new ImportPlan();

        string text;
        try
        {
            text = Csv.Decode(file);
        }
        catch (CsvFormatException exception)
        {
            plan.Fatal = exception.Message;
            return plan;
        }

        List<CsvRecord> records;
        try
        {
            records = Csv.Parse(text);
        }
        catch (CsvFormatException exception)
        {
            plan.Fatal = $"line {exception.Line}: {exception.Message}";
            return plan;
        }

        if (records.Count == 0)
        {
            plan.Fatal = "the file is empty";
            return plan;
        }

        var header = records[0].Fields
            .Select(field => field.Trim().ToLowerInvariant())
            .Select((field, index) => (field, index))
            .Where(pair => pair.field.Length > 0)
            .GroupBy(pair => pair.field)
            .ToDictionary(group => group.Key, group => group.First().index);

        var missing = ProductImporter.RequiredColumns.Where(column => !header.ContainsKey(column)).ToList();
        if (missing.Count > 0)
        {
            plan.Fatal = $"the file is missing the column(s): {string.Join(", ", missing)}";
            return plan;
        }

        var data = records.Skip(1)
            .Where(record => record.Fields.Any(field => !string.IsNullOrWhiteSpace(field)))
            .ToList();

        if (data.Count == 0)
        {
            plan.Fatal = "the file has no rows";
            return plan;
        }

        if (data.Count > CatalogRules.MaxImportRows)
        {
            plan.Fatal = $"a file has at most {CatalogRules.MaxImportRows} rows";
            return plan;
        }

        plan.Rows = data.Count;
        var bySlug = new Dictionary<string, ProductPlan>(StringComparer.Ordinal);
        var seenSkus = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var record in data)
        {
            string? Field(string name) =>
                header.TryGetValue(name, out var index) && index < record.Fields.Length
                    ? CatalogRules.Trimmed(record.Fields[index])
                    : null;

            var sku = Field("sku");
            var slug = CatalogRules.NormalizeSlug(Field("product_slug"));
            if (sku is null)
            {
                plan.Errors.Add(new ImportRowError(record.Line, "sku is required"));
                continue;
            }

            if (!CatalogRules.IsValidSlug(slug))
            {
                plan.Errors.Add(new ImportRowError(record.Line, "product_slug must be lowercase letters, digits and hyphens"));
                continue;
            }

            if (!seenSkus.Add(sku))
            {
                plan.Errors.Add(new ImportRowError(record.Line, $"the sku '{sku}' appears twice in this file"));
                continue;
            }

            var nameAr = Field("product_name_ar");
            if (nameAr is null || nameAr.Length > CatalogRules.MaxNameLength)
            {
                plan.Errors.Add(new ImportRowError(record.Line, "product_name_ar is required"));
                continue;
            }

            if (!TryParseMoney(Field("price"), out var price) || price < 0)
            {
                plan.Errors.Add(new ImportRowError(record.Line, "price must be a number, and not negative"));
                continue;
            }

            decimal? compareAt = null;
            if (Field("compare_at_price") is { } compareText)
            {
                if (!TryParseMoney(compareText, out var parsed) || parsed < 0)
                {
                    plan.Errors.Add(new ImportRowError(record.Line, "compare_at_price must be a number, and not negative"));
                    continue;
                }

                compareAt = parsed;
            }

            decimal? cost = null;
            if (Field("cost") is { } costText)
            {
                if (!includeCost)
                {
                    plan.Errors.Add(new ImportRowError(record.Line, "cost requires the catalog:cost permission"));
                    continue;
                }

                if (!TryParseMoney(costText, out var parsed) || parsed < 0)
                {
                    plan.Errors.Add(new ImportRowError(record.Line, "cost must be a number, and not negative"));
                    continue;
                }

                cost = parsed;
            }

            var status = Field("status")?.ToLowerInvariant() ?? ProductStatus.Draft;
            if (!ProductStatus.IsValid(status))
            {
                plan.Errors.Add(new ImportRowError(record.Line, $"status must be one of: {string.Join(", ", ProductStatus.All)}"));
                continue;
            }

            var barcode = Field("barcode");
            if (barcode is not null && barcode.Length > CatalogRules.MaxBarcodeLength)
            {
                plan.Errors.Add(new ImportRowError(record.Line, $"barcode must be at most {CatalogRules.MaxBarcodeLength} characters"));
                continue;
            }

            var isActive = true;
            if (Field("is_active") is { } activeText)
            {
                if (!TryParseBool(activeText, out isActive))
                {
                    plan.Errors.Add(new ImportRowError(record.Line, "is_active must be true or false"));
                    continue;
                }
            }

            var pairs = new List<(string Option, string Value)>();
            var optionProblem = false;
            for (var number = 1; number <= CatalogRules.MaxOptionsPerProduct; number++)
            {
                var optionName = Field($"option{number}_name");
                var optionValue = Field($"option{number}_value");
                if (optionName is null && optionValue is null)
                {
                    continue;
                }

                if (optionName is null || optionValue is null)
                {
                    plan.Errors.Add(new ImportRowError(record.Line,
                        $"option{number}_name and option{number}_value go together"));
                    optionProblem = true;
                    break;
                }

                pairs.Add((optionName, optionValue));
            }

            if (optionProblem)
            {
                continue;
            }

            if (!bySlug.TryGetValue(slug, out var product))
            {
                product = new ProductPlan { Slug = slug, NameAr = nameAr, FirstLine = record.Line };
                bySlug[slug] = product;
                plan.Products.Add(product);
            }
            else if (!string.Equals(product.NameAr, nameAr, StringComparison.Ordinal))
            {
                plan.Errors.Add(new ImportRowError(record.Line,
                    $"the product '{slug}' has two different product_name_ar values"));
                continue;
            }

            product.NameEn ??= Field("product_name_en");
            product.CategorySlug ??= CatalogRules.NormalizeSlug(Field("category_slug")) is { Length: > 0 } category ? category : null;
            if (product.FirstLine == record.Line)
            {
                product.Status = status;
            }
            else if (product.Status != status)
            {
                plan.Errors.Add(new ImportRowError(record.Line,
                    $"the product '{slug}' has two different status values"));
                continue;
            }

            if (product.OptionNames.Count == 0 && product.Rows.Count == 0)
            {
                foreach (var pair in pairs)
                {
                    product.OptionNames.Add(pair.Option);
                    product.OptionValues[pair.Option] = [];
                }
            }

            if (pairs.Count != product.OptionNames.Count
                || pairs.Select(pair => pair.Option).Where((name, index) => name != product.OptionNames[index]).Any())
            {
                plan.Errors.Add(new ImportRowError(record.Line,
                    $"the product '{slug}' has to use the same options on every row"));
                continue;
            }

            foreach (var pair in pairs)
            {
                if (!product.OptionValues[pair.Option].Contains(pair.Value, StringComparer.OrdinalIgnoreCase))
                {
                    product.OptionValues[pair.Option].Add(pair.Value);
                }
            }

            product.Rows.Add(new VariantPlan
            {
                Line = record.Line,
                Sku = sku,
                Price = price,
                CompareAtPrice = compareAt,
                Barcode = barcode,
                IsActive = isActive,
                Cost = cost,
                ValueIds = pairs,
            });
        }

        // The same combination twice inside one product is the same sellable thing twice.
        foreach (var product in plan.Products)
        {
            // A product with no options has one sellable thing per SKU, so there is no
            // combination to collide: the SKU is what makes those rows distinct.
            if (product.OptionNames.Count == 0)
            {
                continue;
            }

            var combinations = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in product.Rows)
            {
                var signature = string.Join("|", row.ValueIds.Select(pair => $"{pair.Option}={pair.Value}".ToLowerInvariant()));
                if (!combinations.Add(signature))
                {
                    plan.Errors.Add(new ImportRowError(row.Line,
                        $"the product '{product.Slug}' has two rows with the same option values"));
                }
            }
        }

        return plan;
    }

    private static bool TryParseMoney(string? text, out decimal value)
    {
        value = 0m;
        return text is not null
            && decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out value);
    }

    private static bool TryParseBool(string text, out bool value)
    {
        switch (text.Trim().ToLowerInvariant())
        {
            case "true" or "1" or "yes":
                value = true;
                return true;
            case "false" or "0" or "no":
                value = false;
                return true;
            default:
                value = false;
                return false;
        }
    }
}
