using System.Globalization;
using System.Text;
using Bdaey.Api.Identity;
using Bdaey.Api.Tenancy;
using Npgsql;

namespace Bdaey.Api.Catalog;

/// <summary>
/// Products, their options, their variants and the cost that sits beside them.
///
/// Two rules shape everything here. Money is the owner's: a variant's cost is read and
/// written only when the caller holds catalog:cost, and every other read never selects
/// it at all. And a product is never deleted: it moves to archived, so an old order keeps
/// a name and a price to show.
///
/// Every write takes the product row's lock, checks the version the caller read, and
/// bumps it, so two people editing the same product cannot silently overwrite each other.
/// </summary>
public sealed class ProductStore
{
    private readonly TenantSession _session;
    private readonly TenantDb _db;

    public ProductStore(TenantSession session, TenantDb db)
    {
        _session = session;
        _db = db;
    }

    public Task<ProductPage> ListAsync(
        string? query,
        string? category,
        string? status,
        string? cursor,
        int limit,
        CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                var (cursorUpdatedAt, cursorId) = DecodeCursor(cursor);
                var take = Math.Clamp(limit, 1, CatalogRules.MaxPageSize);

                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    with filtered as (
                        select p.id, p.category_id, p.name_ar, p.name_en, p.slug, p.status,
                               p.version, p.updated_at,
                               (select count(*) from variants v
                                 where v.tenant_id = p.tenant_id and v.product_id = p.id) as variant_count,
                               (select min(v.price) from variants v
                                 where v.tenant_id = p.tenant_id and v.product_id = p.id and v.is_active) as min_price,
                               (select max(v.price) from variants v
                                 where v.tenant_id = p.tenant_id and v.product_id = p.id and v.is_active) as max_price
                        from products p
                        where p.tenant_id = @tenantId
                          and (@status::text is null or p.status = @status::text)
                          and (@q::text is null
                               or p.name_ar ilike @q
                               or coalesce(p.name_en, '') ilike @q
                               or p.slug ilike @q)
                          and (@categoryId::uuid is null
                               or p.category_id = @categoryId::uuid
                               or p.category_id in (select c.id from categories c
                                                     where c.tenant_id = p.tenant_id
                                                       and c.parent_id = @categoryId))
                          and (@cursorUpdatedAt::timestamptz is null
                               or (p.updated_at, p.id) < (@cursorUpdatedAt::timestamptz, @cursorId::uuid))
                        order by p.updated_at desc, p.id desc
                        limit @take
                    )
                    select id, category_id, name_ar, name_en, slug, status, version,
                           variant_count, min_price, max_price, updated_at
                    from filtered
                    """;
                command.Parameters.AddWithValue("@tenantId", _session.TenantId);
                command.Parameters.AddWithValue("@status", (object?)status ?? DBNull.Value);
                command.Parameters.AddWithValue("@q", (object?)(string.IsNullOrWhiteSpace(query) ? null : $"%{query.Trim()}%") ?? DBNull.Value);
                command.Parameters.AddWithValue("@categoryId", (object?)ParseGuid(category) ?? DBNull.Value);
                command.Parameters.AddWithValue("@cursorUpdatedAt", (object?)cursorUpdatedAt ?? DBNull.Value);
                command.Parameters.AddWithValue("@cursorId", (object?)cursorId ?? DBNull.Value);
                command.Parameters.AddWithValue("@take", take + 1);

                var items = new List<ProductListItem>();
                await using var reader = await command.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    items.Add(new ProductListItem(
                        reader.GetGuid(0),
                        reader.IsDBNull(1) ? null : reader.GetGuid(1),
                        reader.GetString(2),
                        reader.IsDBNull(3) ? null : reader.GetString(3),
                        reader.GetString(4),
                        reader.GetString(5),
                        reader.GetInt32(6),
                        (int)reader.GetInt64(7),
                        reader.IsDBNull(8) ? null : reader.GetDecimal(8),
                        reader.IsDBNull(9) ? null : reader.GetDecimal(9),
                        reader.GetDateTime(10)));
                }

                string? next = null;
                if (items.Count > take)
                {
                    items.RemoveAt(items.Count - 1);
                    var last = items[^1];
                    next = EncodeCursor(last.UpdatedAt, last.Id);
                }

                return new ProductPage(items, next);
            },
            cancellationToken);

    public Task<ProductRecord?> GetAsync(Guid id, bool includeCost, CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) => await LoadAsync(connection, transaction, id, includeCost, ct),
            cancellationToken);

    public Task<CatalogWriteResult<ProductRecord>> CreateAsync(
        ProductInput input,
        Guid actorUserId,
        bool includeCost,
        CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                var problem = Validate(input, requireAll: true);
                if (problem is not null)
                {
                    return CatalogWriteResult<ProductRecord>.Rejected(problem);
                }

                var slug = CatalogRules.NormalizeSlug(input.Slug);
                if (await SlugTakenAsync(connection, transaction, slug, null, ct))
                {
                    return CatalogWriteResult<ProductRecord>.Conflict("a product with that slug already exists");
                }

                if (input.CategoryId is { } categoryId
                    && !await CategoryExistsAsync(connection, transaction, categoryId, ct))
                {
                    return CatalogWriteResult<ProductRecord>.Rejected("no such category");
                }

                var productId = Guid.NewGuid();
                await using (var insert = connection.CreateCommand())
                {
                    insert.Transaction = transaction;
                    insert.CommandText = """
                        insert into products (tenant_id, id, category_id, name_ar, name_en, slug,
                                              description_ar, description_en, status)
                        values (@tenantId, @id, @categoryId, @nameAr, @nameEn, @slug, @descriptionAr,
                                @descriptionEn, @status)
                        """;
                    insert.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    insert.Parameters.AddWithValue("@id", productId);
                    insert.Parameters.AddWithValue("@categoryId", (object?)input.CategoryId ?? DBNull.Value);
                    insert.Parameters.AddWithValue("@nameAr", CatalogRules.Trimmed(input.NameAr)!);
                    insert.Parameters.AddWithValue("@nameEn", (object?)CatalogRules.Trimmed(input.NameEn) ?? DBNull.Value);
                    insert.Parameters.AddWithValue("@slug", slug);
                    insert.Parameters.AddWithValue("@descriptionAr", (object?)CatalogRules.Trimmed(input.DescriptionAr) ?? DBNull.Value);
                    insert.Parameters.AddWithValue("@descriptionEn", (object?)CatalogRules.Trimmed(input.DescriptionEn) ?? DBNull.Value);
                    insert.Parameters.AddWithValue("@status", input.Status ?? ProductStatus.Draft);
                    await insert.ExecuteNonQueryAsync(ct);
                }

                var written = await WriteOptionsAndVariantsAsync(
                    connection, transaction, productId, input, [], includeCost, ct);
                if (written is not null)
                {
                    return CatalogWriteResult<ProductRecord>.Rejected(written);
                }

                var stateProblem = await CheckProductStateAsync(connection, transaction, productId, input.Status ?? ProductStatus.Draft, ct);
                if (stateProblem is not null)
                {
                    return CatalogWriteResult<ProductRecord>.Rejected(stateProblem);
                }

                await AuditAsync(connection, transaction, actorUserId, AuditActions.ProductCreated, productId,
                    new { slug, status = input.Status ?? ProductStatus.Draft }, ct);

                var created = await LoadAsync(connection, transaction, productId, includeCost, ct);
                return CatalogWriteResult<ProductRecord>.Ok(created!);
            },
            cancellationToken);

    public Task<CatalogWriteResult<ProductRecord>> UpdateAsync(
        Guid id,
        ProductInput input,
        Guid actorUserId,
        bool includeCost,
        CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                if (input.Version is null)
                {
                    return CatalogWriteResult<ProductRecord>.Rejected("version is required");
                }

                var problem = Validate(input, requireAll: false);
                if (problem is not null)
                {
                    return CatalogWriteResult<ProductRecord>.Rejected(problem);
                }

                var current = await LoadAsync(connection, transaction, id, includeCost, ct, forUpdate: true);
                if (current is null)
                {
                    return CatalogWriteResult<ProductRecord>.NotFound("no such product");
                }

                if (current.Version != input.Version.Value)
                {
                    return CatalogWriteResult<ProductRecord>.Conflict(
                        $"the product is at version {current.Version}; reload it and try again");
                }

                var slug = input.Slug is null ? current.Slug : CatalogRules.NormalizeSlug(input.Slug);
                if (input.Slug is not null && await SlugTakenAsync(connection, transaction, slug, id, ct))
                {
                    return CatalogWriteResult<ProductRecord>.Conflict("a product with that slug already exists");
                }

                if (input.CategoryId is { } categoryId
                    && !await CategoryExistsAsync(connection, transaction, categoryId, ct))
                {
                    return CatalogWriteResult<ProductRecord>.Rejected("no such category");
                }

                var status = input.Status ?? current.Status;
                if (!ProductStatus.IsValid(status))
                {
                    return CatalogWriteResult<ProductRecord>.Rejected(
                        $"status must be one of: {string.Join(", ", ProductStatus.All)}");
                }

                await using (var update = connection.CreateCommand())
                {
                    update.Transaction = transaction;
                    update.CommandText = """
                        update products
                        set category_id = @categoryId,
                            name_ar = coalesce(@nameAr, name_ar),
                            name_en = coalesce(@nameEn, name_en),
                            slug = @slug,
                            description_ar = coalesce(@descriptionAr, description_ar),
                            description_en = coalesce(@descriptionEn, description_en),
                            status = @status,
                            version = version + 1,
                            updated_at = now()
                        where tenant_id = @tenantId and id = @id
                        """;
                    update.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    update.Parameters.AddWithValue("@id", id);
                    update.Parameters.AddWithValue("@categoryId", (object?)(input.CategoryId ?? current.CategoryId) ?? DBNull.Value);
                    update.Parameters.AddWithValue("@nameAr", (object?)CatalogRules.Trimmed(input.NameAr) ?? DBNull.Value);
                    update.Parameters.AddWithValue("@nameEn", (object?)CatalogRules.Trimmed(input.NameEn) ?? DBNull.Value);
                    update.Parameters.AddWithValue("@slug", slug);
                    update.Parameters.AddWithValue("@descriptionAr", (object?)CatalogRules.Trimmed(input.DescriptionAr) ?? DBNull.Value);
                    update.Parameters.AddWithValue("@descriptionEn", (object?)CatalogRules.Trimmed(input.DescriptionEn) ?? DBNull.Value);
                    update.Parameters.AddWithValue("@status", status);
                    await update.ExecuteNonQueryAsync(ct);
                }

                // Options and variants are replaced as a whole only when the caller sent
                // them; a PATCH that changes the name leaves them alone.
                // Options and variants are replaced only when the caller sent them; a PATCH
                // that changes the name leaves them alone.
                if (input.Options is not null || input.Variants is not null)
                {
                    var replaceOptions = input.Options is not null;

                    var merged = new ProductInput(
                        input.NameAr, input.NameEn, input.Slug, input.DescriptionAr, input.DescriptionEn,
                        status, input.CategoryId ?? current.CategoryId,
                        input.Options ?? ToOptionInputs(current.Options),
                        input.Variants
                            ?? (replaceOptions
                                ? ToVariantInputsWithSelection(current.Options, current.Variants)
                                : ToVariantInputs(current.Variants)),
                        input.Version);

                    var replaceProblem = Validate(merged, requireAll: true);
                    if (replaceProblem is not null)
                    {
                        return CatalogWriteResult<ProductRecord>.Rejected(replaceProblem);
                    }

                    // The options are the disposable half: when they are being replaced, their
                    // values go, and every variant link to them goes with the values. The
                    // variants themselves are never deleted: their ids are what stock rows,
                    // receipts and order lines point at, and the application role has no DELETE
                    // on that table at all.
                    if (replaceOptions)
                    {
                        await DeleteOptionsAsync(connection, transaction, id, ct);
                    }

                    var written = await WriteOptionsAndVariantsAsync(
                        connection, transaction, id, replaceOptions ? merged : merged with { Options = null }, current.Variants, includeCost, ct);
                    if (written is not null)
                    {
                        return CatalogWriteResult<ProductRecord>.Rejected(written);
                    }
                }

                var stateProblem = await CheckProductStateAsync(connection, transaction, id, status, ct);
                if (stateProblem is not null)
                {
                    return CatalogWriteResult<ProductRecord>.Rejected(stateProblem);
                }

                await AuditAsync(connection, transaction, actorUserId, AuditActions.ProductUpdated, id,
                    new { slug, status }, ct);

                var updated = await LoadAsync(connection, transaction, id, includeCost, ct);
                return CatalogWriteResult<ProductRecord>.Ok(updated!);
            },
            cancellationToken);

    /// <summary>One variant, with its cost only when the caller holds catalog:cost.</summary>
    public Task<CatalogWriteResult<VariantRecord>> GetVariantAsync(
        Guid id,
        bool includeCost,
        CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                var variant = await LoadVariantAsync(connection, transaction, id, includeCost, ct);
                return variant is null
                    ? CatalogWriteResult<VariantRecord>.NotFound("no such variant")
                    : CatalogWriteResult<VariantRecord>.Ok(variant);
            },
            cancellationToken);

    /// <summary>
    /// A variant by barcode. Tenant scoped like everything else: the same barcode may
    /// exist in another shop, and that shop's row is invisible here.
    /// </summary>
    public Task<CatalogWriteResult<VariantRecord>> GetVariantByBarcodeAsync(
        string barcode,
        bool includeCost,
        CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    select id from variants
                    where tenant_id = @tenantId and barcode = @barcode
                    """;
                command.Parameters.AddWithValue("@tenantId", _session.TenantId);
                command.Parameters.AddWithValue("@barcode", barcode);

                var id = await command.ExecuteScalarAsync(ct);
                if (id is not Guid variantId)
                {
                    return CatalogWriteResult<VariantRecord>.NotFound("no variant has that barcode");
                }

                var variant = await LoadVariantAsync(connection, transaction, variantId, includeCost, ct);
                return variant is null
                    ? CatalogWriteResult<VariantRecord>.NotFound("no variant has that barcode")
                    : CatalogWriteResult<VariantRecord>.Ok(variant);
            },
            cancellationToken);

    /// <summary>
    /// Changes one variant. The version is the product's, because that is the document a
    /// person edits: two people changing different variants of one product still collide.
    /// </summary>
    public Task<CatalogWriteResult<VariantRecord>> UpdateVariantAsync(
        Guid id,
        VariantInput input,
        int? version,
        Guid actorUserId,
        bool includeCost,
        CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                if (version is null)
                {
                    return CatalogWriteResult<VariantRecord>.Rejected("version is required");
                }

                var existing = await LoadVariantAsync(connection, transaction, id, includeCost, ct);
                if (existing is null)
                {
                    return CatalogWriteResult<VariantRecord>.NotFound("no such variant");
                }

                var product = await LockProductAsync(connection, transaction, existing.ProductId, ct);
                if (product is null)
                {
                    return CatalogWriteResult<VariantRecord>.NotFound("no such variant");
                }

                if (product.Value.Version != version.Value)
                {
                    return CatalogWriteResult<VariantRecord>.Conflict(
                        $"the product is at version {product.Value.Version}; reload it and try again");
                }

                var sku = CatalogRules.Trimmed(input.Sku) ?? existing.Sku;
                var barcode = input.Barcode is null ? existing.Barcode : CatalogRules.Trimmed(input.Barcode);
                var price = input.Price ?? existing.Price;
                var compareAt = input.CompareAtPrice ?? existing.CompareAtPrice;
                var isActive = input.IsActive ?? existing.IsActive;
                var selection = input.OptionValueIds ?? existing.OptionValueIds;

                var problem = ValidateVariantFields(sku, barcode, price, compareAt);
                if (problem is not null)
                {
                    return CatalogWriteResult<VariantRecord>.Rejected(problem);
                }

                if (await SkuTakenAsync(connection, transaction, sku, id, ct))
                {
                    return CatalogWriteResult<VariantRecord>.Conflict("another variant already has that sku");
                }

                if (barcode is not null && await BarcodeTakenAsync(connection, transaction, barcode, id, ct))
                {
                    return CatalogWriteResult<VariantRecord>.Conflict("another variant already has that barcode");
                }

                if (input.OptionValueIds is not null)
                {
                    var linkProblem = await CheckSelectionAsync(
                        connection, transaction, existing.ProductId, input.OptionValueIds, id, ct);
                    if (linkProblem is not null)
                    {
                        return CatalogWriteResult<VariantRecord>.Rejected(linkProblem);
                    }
                }

                await using (var update = connection.CreateCommand())
                {
                    update.Transaction = transaction;
                    update.CommandText = """
                        update variants
                        set sku = @sku, barcode = @barcode, price = @price,
                            compare_at_price = @compareAtPrice, is_active = @isActive
                        where tenant_id = @tenantId and id = @id
                        """;
                    update.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    update.Parameters.AddWithValue("@id", id);
                    update.Parameters.AddWithValue("@sku", sku);
                    update.Parameters.AddWithValue("@barcode", (object?)barcode ?? DBNull.Value);
                    update.Parameters.AddWithValue("@price", price);
                    update.Parameters.AddWithValue("@compareAtPrice", (object?)compareAt ?? DBNull.Value);
                    update.Parameters.AddWithValue("@isActive", isActive);
                    await update.ExecuteNonQueryAsync(ct);
                }

                if (input.OptionValueIds is not null)
                {
                    await using var clear = connection.CreateCommand();
                    clear.Transaction = transaction;
                    clear.CommandText = "delete from variant_option_values where tenant_id = @tenantId and variant_id = @id";
                    clear.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    clear.Parameters.AddWithValue("@id", id);
                    await clear.ExecuteNonQueryAsync(ct);

                    foreach (var valueId in input.OptionValueIds)
                    {
                        await InsertLinkAsync(connection, transaction, id, valueId, ct);
                    }
                }

                // The cost is only touched by someone who may see it: a caller without
                // catalog:cost sending one is refused rather than silently ignored.
                if (input.Cost is not null)
                {
                    if (!includeCost)
                    {
                        return CatalogWriteResult<VariantRecord>.Rejected("cost requires the catalog:cost permission");
                    }

                    if (input.Cost < 0)
                    {
                        return CatalogWriteResult<VariantRecord>.Rejected("cost must not be negative");
                    }

                    await using var cost = connection.CreateCommand();
                    cost.Transaction = transaction;
                    cost.CommandText = """
                        insert into variant_costs (tenant_id, variant_id, cost)
                        values (@tenantId, @id, @cost)
                        on conflict (tenant_id, variant_id) do update set cost = excluded.cost
                        """;
                    cost.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    cost.Parameters.AddWithValue("@id", id);
                    cost.Parameters.AddWithValue("@cost", input.Cost.Value);
                    await cost.ExecuteNonQueryAsync(ct);
                }

                var status = product.Value.Status;
                var stateProblem = await CheckProductStateAsync(connection, transaction, existing.ProductId, status, ct);
                if (stateProblem is not null)
                {
                    return CatalogWriteResult<VariantRecord>.Rejected(stateProblem);
                }

                await using (var bump = connection.CreateCommand())
                {
                    bump.Transaction = transaction;
                    bump.CommandText = """
                        update products set version = version + 1, updated_at = now()
                        where tenant_id = @tenantId and id = @id
                        """;
                    bump.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    bump.Parameters.AddWithValue("@id", existing.ProductId);
                    await bump.ExecuteNonQueryAsync(ct);
                }

                await AuditAsync(connection, transaction, actorUserId, AuditActions.VariantUpdated, id,
                    new { sku, price, isActive }, ct);

                var updated = await LoadVariantAsync(connection, transaction, id, includeCost, ct);
                return CatalogWriteResult<VariantRecord>.Ok(updated!);
            },
            cancellationToken);

    /// <summary>The fields every variant needs, whoever writes it: the API or an import.</summary>
    public static string? ValidateVariantFields(string? sku, string? barcode, decimal price, decimal? compareAtPrice)
    {
        var trimmed = CatalogRules.Trimmed(sku);
        if (trimmed is null)
        {
            return "sku is required";
        }

        if (trimmed.Length > CatalogRules.MaxSkuLength)
        {
            return $"sku must be at most {CatalogRules.MaxSkuLength} characters";
        }

        if (barcode is not null && barcode.Length > CatalogRules.MaxBarcodeLength)
        {
            return $"barcode must be at most {CatalogRules.MaxBarcodeLength} characters";
        }

        if (price < 0)
        {
            return "price must not be negative";
        }

        return compareAtPrice < 0 ? "compareAtPrice must not be negative" : null;
    }

    /// <summary>Checks a product payload before anything is written.</summary>
    public static string? Validate(ProductInput input, bool requireAll)
    {
        if (requireAll || input.NameAr is not null)
        {
            if (CatalogRules.CheckName(input.NameAr, "nameAr") is { } nameProblem)
            {
                return nameProblem;
            }
        }

        if (input.Slug is not null && !CatalogRules.IsValidSlug(CatalogRules.NormalizeSlug(input.Slug)))
        {
            return "slug must be lowercase letters, digits and hyphens";
        }

        if (requireAll && input.Slug is null)
        {
            return "slug is required";
        }

        if (input.Status is not null && !ProductStatus.IsValid(input.Status))
        {
            return $"status must be one of: {string.Join(", ", ProductStatus.All)}";
        }

        foreach (var (text, field) in new[]
                 {
                     (input.NameEn, "nameEn"),
                     (input.DescriptionAr, "descriptionAr"),
                     (input.DescriptionEn, "descriptionEn"),
                 })
        {
            var max = field == "nameEn" ? CatalogRules.MaxNameLength : CatalogRules.MaxDescriptionLength;
            if (CatalogRules.CheckOptional(text, max, field) is { } problem)
            {
                return problem;
            }
        }

        if (input.Options is { } options)
        {
            if (options.Count > CatalogRules.MaxOptionsPerProduct)
            {
                return $"a product has at most {CatalogRules.MaxOptionsPerProduct} options";
            }

            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var option in options)
            {
                var name = CatalogRules.Trimmed(option.Name);
                if (name is null)
                {
                    return "every option needs a name";
                }

                if (name.Length > CatalogRules.MaxOptionNameLength)
                {
                    return $"an option name must be at most {CatalogRules.MaxOptionNameLength} characters";
                }

                if (!names.Add(name))
                {
                    return $"the option '{name}' appears twice";
                }

                var values = option.Values?.Select(CatalogRules.Trimmed).ToList() ?? [];
                if (values.Count == 0 || values.Any(value => value is null))
                {
                    return $"the option '{name}' needs at least one value";
                }

                if (values.Any(value => value!.Length > CatalogRules.MaxOptionValueLength))
                {
                    return $"an option value must be at most {CatalogRules.MaxOptionValueLength} characters";
                }

                if (values.Distinct(StringComparer.OrdinalIgnoreCase).Count() != values.Count)
                {
                    return $"the option '{name}' has a repeated value";
                }
            }
        }

        if (input.Variants is { } variants)
        {
            if (variants.Count == 0)
            {
                return "a product needs at least one variant";
            }

            var skus = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var combinations = new HashSet<string>(StringComparer.Ordinal);
            var optionCount = input.Options?.Count ?? 0;

            foreach (var variant in variants)
            {
                var fields = ValidateVariantFields(variant.Sku, CatalogRules.Trimmed(variant.Barcode), variant.Price ?? 0m, variant.CompareAtPrice);
                if (fields is not null)
                {
                    return fields;
                }

                if (variant.Price is null)
                {
                    return "every variant needs a price";
                }

                if (!skus.Add(CatalogRules.Trimmed(variant.Sku)!))
                {
                    return $"the sku '{CatalogRules.Trimmed(variant.Sku)}' appears twice";
                }

                if (variant.Selection is { } selection)
                {
                    if (selection.Count != optionCount)
                    {
                        return "every variant must pick one value of every option";
                    }

                    var picked = selection
                        .Select(pick => (Option: pick.Option ?? -1, Value: pick.Value ?? -1))
                        .OrderBy(pick => pick.Option)
                        .ToList();

                    if (picked.Select(pick => pick.Option).Distinct().Count() != optionCount
                        || picked.Any(pick => pick.Option < 0 || pick.Option >= optionCount || pick.Value < 0))
                    {
                        return "every variant must pick one value of every option";
                    }

                    var signature = string.Join(",", picked.Select(pick => $"{pick.Option}:{pick.Value}"));
                    if (!combinations.Add(signature))
                    {
                        return "two variants have the same combination of option values";
                    }
                }
                else if (optionCount > 0 && variant.OptionValueIds is null)
                {
                    return "every variant must pick one value of every option";
                }
            }
        }
        else if (requireAll)
        {
            return "a product needs at least one variant";
        }

        return null;
    }

    private async Task<string?> WriteOptionsAndVariantsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid productId,
        ProductInput input,
        List<VariantRecord> existing,
        bool includeCost,
        CancellationToken cancellationToken)
    {
        var valueIds = new Dictionary<(int Option, int Value), Guid>();
        var options = input.Options ?? [];

        for (var optionIndex = 0; optionIndex < options.Count; optionIndex++)
        {
            var option = options[optionIndex];
            var optionId = Guid.NewGuid();
            await using (var insert = connection.CreateCommand())
            {
                insert.Transaction = transaction;
                insert.CommandText = """
                    insert into product_options (tenant_id, id, product_id, name, sort)
                    values (@tenantId, @id, @productId, @name, @sort)
                    """;
                insert.Parameters.AddWithValue("@tenantId", _session.TenantId);
                insert.Parameters.AddWithValue("@id", optionId);
                insert.Parameters.AddWithValue("@productId", productId);
                insert.Parameters.AddWithValue("@name", CatalogRules.Trimmed(option.Name)!);
                insert.Parameters.AddWithValue("@sort", optionIndex);
                await insert.ExecuteNonQueryAsync(cancellationToken);
            }

            var values = option.Values ?? [];
            for (var valueIndex = 0; valueIndex < values.Count; valueIndex++)
            {
                var valueId = Guid.NewGuid();
                await using var insert = connection.CreateCommand();
                insert.Transaction = transaction;
                insert.CommandText = """
                    insert into product_option_values (tenant_id, id, option_id, value, sort)
                    values (@tenantId, @id, @optionId, @value, @sort)
                    """;
                insert.Parameters.AddWithValue("@tenantId", _session.TenantId);
                insert.Parameters.AddWithValue("@id", valueId);
                insert.Parameters.AddWithValue("@optionId", optionId);
                insert.Parameters.AddWithValue("@value", CatalogRules.Trimmed(values[valueIndex])!);
                insert.Parameters.AddWithValue("@sort", valueIndex);
                await insert.ExecuteNonQueryAsync(cancellationToken);
                valueIds[(optionIndex, valueIndex)] = valueId;
            }
        }

        // The options just written replace what the product had, so every value id a caller
        // loaded before this write is gone. A variant named by one of those ids would be a
        // foreign key violation deep in the write; it is a client mistake, and it is answered
        // as one, with the way out in the sentence.
        var written = input.Options is null ? null : valueIds.Values.ToHashSet();

        // A variant the caller names by id, or by the sku it already has, is updated where it
        // stands: the id survives, and so does everything that points at it.
        var byId = existing.ToDictionary(variant => variant.Id);
        var bySku = existing.ToDictionary(variant => variant.Sku, StringComparer.OrdinalIgnoreCase);
        var kept = new HashSet<Guid>();

        foreach (var variant in input.Variants ?? [])
        {
            VariantRecord? match = null;
            if (variant.Id is { } namedId && byId.TryGetValue(namedId, out var idMatch))
            {
                match = idMatch;
            }
            else if (CatalogRules.Trimmed(variant.Sku) is { } sku && bySku.TryGetValue(sku, out var skuMatch))
            {
                match = skuMatch;
            }

            var variantId = match?.Id ?? Guid.NewGuid();
            var skuValue = CatalogRules.Trimmed(variant.Sku)!;
            var isActive = variant.IsActive ?? true;

            if (match is null)
            {
                await using var insert = connection.CreateCommand();
                insert.Transaction = transaction;
                insert.CommandText = """
                    insert into variants (tenant_id, id, product_id, sku, barcode, price,
                                          compare_at_price, is_active)
                    values (@tenantId, @id, @productId, @sku, @barcode, @price, @compareAtPrice, @isActive)
                    """;
                insert.Parameters.AddWithValue("@tenantId", _session.TenantId);
                insert.Parameters.AddWithValue("@id", variantId);
                insert.Parameters.AddWithValue("@productId", productId);
                insert.Parameters.AddWithValue("@sku", skuValue);
                insert.Parameters.AddWithValue("@barcode", (object?)CatalogRules.Trimmed(variant.Barcode) ?? DBNull.Value);
                insert.Parameters.AddWithValue("@price", variant.Price ?? 0m);
                insert.Parameters.AddWithValue("@compareAtPrice", (object?)variant.CompareAtPrice ?? DBNull.Value);
                insert.Parameters.AddWithValue("@isActive", isActive);
                await insert.ExecuteNonQueryAsync(cancellationToken);
            }
            else
            {
                await using var update = connection.CreateCommand();
                update.Transaction = transaction;
                update.CommandText = """
                    update variants
                    set sku = @sku, barcode = @barcode, price = @price,
                        compare_at_price = @compareAtPrice, is_active = @isActive
                    where tenant_id = @tenantId and id = @id
                    """;
                update.Parameters.AddWithValue("@tenantId", _session.TenantId);
                update.Parameters.AddWithValue("@id", variantId);
                update.Parameters.AddWithValue("@sku", skuValue);
                update.Parameters.AddWithValue("@barcode", (object?)CatalogRules.Trimmed(variant.Barcode) ?? DBNull.Value);
                update.Parameters.AddWithValue("@price", variant.Price ?? match.Price);
                update.Parameters.AddWithValue("@compareAtPrice", (object?)variant.CompareAtPrice ?? DBNull.Value);
                update.Parameters.AddWithValue("@isActive", isActive);
                await update.ExecuteNonQueryAsync(cancellationToken);
            }

            kept.Add(variantId);

            var picked = new List<Guid>();
            if (variant.Selection is { } selection)
            {
                foreach (var pick in selection)
                {
                    if (!valueIds.TryGetValue((pick.Option ?? -1, pick.Value ?? -1), out var valueId))
                    {
                        return "every variant must pick one value of every option";
                    }

                    picked.Add(valueId);
                }
            }
            else if (variant.OptionValueIds is { Count: > 0 } ids)
            {
                picked.AddRange(ids);
            }

            if (written is not null && picked.Any(id => !written.Contains(id)))
            {
                return "a variant names an option value that no longer exists; send selection instead";
            }

            if (match is not null)
            {
                // A variant that keeps its row has its links rewritten from what the caller
                // sent, so the old ones go first: the same link twice is a key violation, and
                // the caller's list is the whole truth about what this variant sells.
                await using var clear = connection.CreateCommand();
                clear.Transaction = transaction;
                clear.CommandText = "delete from variant_option_values where tenant_id = @tenantId and variant_id = @id";
                clear.Parameters.AddWithValue("@tenantId", _session.TenantId);
                clear.Parameters.AddWithValue("@id", variantId);
                await clear.ExecuteNonQueryAsync(cancellationToken);
            }

            foreach (var valueId in picked)
            {
                await InsertLinkAsync(connection, transaction, variantId, valueId, cancellationToken);
            }

            // One value per option, of this product, and a combination no other live variant of
            // it already holds. This runs for a create and for a replace alike, so the same
            // rules answer whether the product is new or being edited.
            var selectionProblem = await CheckSelectionAsync(
                connection, transaction, productId, picked, variantId, cancellationToken);
            if (selectionProblem is not null)
            {
                return selectionProblem;
            }

            if (variant.Cost is { } cost)
            {
                if (!includeCost)
                {
                    return "cost requires the catalog:cost permission";
                }

                if (cost < 0)
                {
                    return "cost must not be negative";
                }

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

        // Whatever the caller left out is retired, never removed: the product stops offering
        // it, the row and every reference to it stay, and it can be brought back later.
        foreach (var variant in existing)
        {
            if (kept.Contains(variant.Id))
            {
                continue;
            }

            await using var retire = connection.CreateCommand();
            retire.Transaction = transaction;
            retire.CommandText = """
                update variants set is_active = false
                where tenant_id = @tenantId and id = @id and is_active
                """;
            retire.Parameters.AddWithValue("@tenantId", _session.TenantId);
            retire.Parameters.AddWithValue("@id", variant.Id);
            await retire.ExecuteNonQueryAsync(cancellationToken);
        }

        return null;
    }

    /// <summary>
    /// The options are the disposable half of a product: replacing them replaces their values,
    /// and the variant links to those values go with them. Called only when the caller actually
    /// sent new options.
    /// </summary>
    private async Task DeleteOptionsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid productId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "delete from product_options where tenant_id = @tenantId and product_id = @productId";
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@productId", productId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>
    /// The one rule that makes "active" mean something: an active product has at least one
    /// variant that is active and priced above zero. A shop that publishes a product nobody
    /// can buy is a support call waiting to happen.
    /// </summary>
    private async Task<string?> CheckProductStateAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid productId,
        string status,
        CancellationToken cancellationToken)
    {
        await using var count = connection.CreateCommand();
        count.Transaction = transaction;
        count.CommandText = "select count(*) from variants where tenant_id = @tenantId and product_id = @productId";
        count.Parameters.AddWithValue("@tenantId", _session.TenantId);
        count.Parameters.AddWithValue("@productId", productId);
        if ((long)(await count.ExecuteScalarAsync(cancellationToken))! == 0)
        {
            return "a product needs at least one variant";
        }

        if (status != ProductStatus.Active)
        {
            return null;
        }

        await using var sellable = connection.CreateCommand();
        sellable.Transaction = transaction;
        sellable.CommandText = """
            select exists (
                select 1 from variants
                where tenant_id = @tenantId and product_id = @productId and is_active and price > 0)
            """;
        sellable.Parameters.AddWithValue("@tenantId", _session.TenantId);
        sellable.Parameters.AddWithValue("@productId", productId);
        return (bool)(await sellable.ExecuteScalarAsync(cancellationToken))!
            ? null
            : "an active product needs an active variant with a price above zero";
    }

    /// <summary>
    /// A variant's option values must be one per option of its own product, and its
    /// combination must be free. This is what stops a variant pointing at a value of
    /// another product, which would render as a product that sells something it does not
    /// offer.
    /// </summary>
    private async Task<string?> CheckSelectionAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid productId,
        List<Guid> optionValueIds,
        Guid? exceptVariantId,
        CancellationToken cancellationToken)
    {
        if (optionValueIds.Count == 0)
        {
            return null;
        }

        if (optionValueIds.Distinct().Count() != optionValueIds.Count)
        {
            return "a variant cannot pick the same value twice";
        }

        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            select o.id
            from product_option_values v
            join product_options o on o.tenant_id = v.tenant_id and o.id = v.option_id
            where v.tenant_id = @tenantId and v.id = any(@ids) and o.product_id = @productId
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@ids", optionValueIds.ToArray());
        command.Parameters.AddWithValue("@productId", productId);

        var options = new List<Guid>();
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                options.Add(reader.GetGuid(0));
            }
        }

        if (options.Count != optionValueIds.Count)
        {
            return "a variant value must belong to an option of the same product";
        }

        if (options.Distinct().Count() != options.Count)
        {
            return "a variant must pick one value per option";
        }

        await using var optionsCount = connection.CreateCommand();
        optionsCount.Transaction = transaction;
        optionsCount.CommandText = "select count(*) from product_options where tenant_id = @tenantId and product_id = @productId";
        optionsCount.Parameters.AddWithValue("@tenantId", _session.TenantId);
        optionsCount.Parameters.AddWithValue("@productId", productId);
        if ((long)(await optionsCount.ExecuteScalarAsync(cancellationToken))! != options.Count)
        {
            return "every variant must pick one value of every option";
        }

        return await CheckCombinationAsync(
            connection, transaction, _session.TenantId, productId, optionValueIds, exceptVariantId, cancellationToken);
    }

    /// <summary>
    /// The combination has to be free: the same set of values on another live variant of this
    /// product is the same sellable thing twice. A retired variant does not count - the shop no
    /// longer offers it, and it must be able to bring a combination back. Shared with the CSV
    /// import, which is another way of saying the same thing about the same product.
    /// </summary>
    internal static async Task<string?> CheckCombinationAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid tenantId,
        Guid productId,
        List<Guid> optionValueIds,
        Guid? exceptVariantId,
        CancellationToken cancellationToken)
    {
        if (optionValueIds.Count == 0)
        {
            return null;
        }

        await using var clash = connection.CreateCommand();
        clash.Transaction = transaction;
        clash.CommandText = """
            select count(*)
            from variants v
            where v.tenant_id = @tenantId and v.product_id = @productId and v.is_active
              and (@exceptId::uuid is null or v.id <> @exceptId::uuid)
              and (select count(*) from variant_option_values l
                    where l.tenant_id = v.tenant_id and l.variant_id = v.id
                      and l.option_value_id = any(@ids)) = @idsCount
              and (select count(*) from variant_option_values l
                    where l.tenant_id = v.tenant_id and l.variant_id = v.id) = @idsCount
            """;
        clash.Parameters.AddWithValue("@tenantId", tenantId);
        clash.Parameters.AddWithValue("@productId", productId);
        clash.Parameters.AddWithValue("@exceptId", (object?)exceptVariantId ?? DBNull.Value);
        clash.Parameters.AddWithValue("@ids", optionValueIds.ToArray());
        clash.Parameters.AddWithValue("@idsCount", optionValueIds.Count);

        return (long)(await clash.ExecuteScalarAsync(cancellationToken))! == 0
            ? null
            : "another variant already has that combination of option values";
    }

    private async Task InsertLinkAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid variantId,
        Guid optionValueId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            insert into variant_option_values (tenant_id, variant_id, option_value_id)
            values (@tenantId, @variantId, @optionValueId)
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@variantId", variantId);
        command.Parameters.AddWithValue("@optionValueId", optionValueId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task<ProductRecord?> LoadAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid id,
        bool includeCost,
        CancellationToken cancellationToken,
        bool forUpdate = false)
    {
        Guid? categoryId;
        string nameAr, slug, status;
        string? nameEn, descriptionAr, descriptionEn;
        int version;
        DateTime createdAt, updatedAt;

        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = $"""
                select category_id, name_ar, name_en, slug, description_ar, description_en,
                       status, version, created_at, updated_at
                from products
                where tenant_id = @tenantId and id = @id
                {(forUpdate ? "for update" : string.Empty)}
                """;
            command.Parameters.AddWithValue("@tenantId", _session.TenantId);
            command.Parameters.AddWithValue("@id", id);

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                return null;
            }

            categoryId = reader.IsDBNull(0) ? null : reader.GetGuid(0);
            nameAr = reader.GetString(1);
            nameEn = reader.IsDBNull(2) ? null : reader.GetString(2);
            slug = reader.GetString(3);
            descriptionAr = reader.IsDBNull(4) ? null : reader.GetString(4);
            descriptionEn = reader.IsDBNull(5) ? null : reader.GetString(5);
            status = reader.GetString(6);
            version = reader.GetInt32(7);
            createdAt = reader.GetDateTime(8);
            updatedAt = reader.GetDateTime(9);
        }

        var options = await LoadOptionsAsync(connection, transaction, id, cancellationToken);
        var variants = await LoadVariantsAsync(connection, transaction, id, includeCost, cancellationToken);
        var images = await LoadImagesAsync(connection, transaction, id, cancellationToken);

        return new ProductRecord(
            id, categoryId, nameAr, nameEn, slug, descriptionAr, descriptionEn, status,
            version, createdAt, updatedAt, options, variants, images);
    }

    private async Task<List<OptionRecord>> LoadOptionsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid productId,
        CancellationToken cancellationToken)
    {
        var values = new Dictionary<Guid, List<OptionValueRecord>>();
        await using (var valueCommand = connection.CreateCommand())
        {
            valueCommand.Transaction = transaction;
            valueCommand.CommandText = """
                select v.option_id, v.id, v.value, v.sort
                from product_option_values v
                join product_options o on o.tenant_id = v.tenant_id and o.id = v.option_id
                where o.tenant_id = @tenantId and o.product_id = @productId
                order by v.sort, v.value
                """;
            valueCommand.Parameters.AddWithValue("@tenantId", _session.TenantId);
            valueCommand.Parameters.AddWithValue("@productId", productId);

            await using var reader = await valueCommand.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                var optionId = reader.GetGuid(0);
                if (!values.TryGetValue(optionId, out var list))
                {
                    list = [];
                    values[optionId] = list;
                }

                list.Add(new OptionValueRecord(reader.GetGuid(1), reader.GetString(2), reader.GetInt32(3)));
            }
        }

        var options = new List<OptionRecord>();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            select id, name, sort from product_options
            where tenant_id = @tenantId and product_id = @productId
            order by sort, name
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@productId", productId);

        await using var optionReader = await command.ExecuteReaderAsync(cancellationToken);
        while (await optionReader.ReadAsync(cancellationToken))
        {
            var optionId = optionReader.GetGuid(0);
            options.Add(new OptionRecord(
                optionId,
                optionReader.GetString(1),
                optionReader.GetInt32(2),
                values.TryGetValue(optionId, out var found) ? found : []));
        }

        return options;
    }

    private async Task<List<VariantRecord>> LoadVariantsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid productId,
        bool includeCost,
        CancellationToken cancellationToken)
    {
        var links = new Dictionary<Guid, List<Guid>>();
        await using (var linkCommand = connection.CreateCommand())
        {
            linkCommand.Transaction = transaction;
            linkCommand.CommandText = """
                select l.variant_id, l.option_value_id
                from variant_option_values l
                join variants v on v.tenant_id = l.tenant_id and v.id = l.variant_id
                where v.tenant_id = @tenantId and v.product_id = @productId
                """;
            linkCommand.Parameters.AddWithValue("@tenantId", _session.TenantId);
            linkCommand.Parameters.AddWithValue("@productId", productId);

            await using var reader = await linkCommand.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                var variantId = reader.GetGuid(0);
                if (!links.TryGetValue(variantId, out var list))
                {
                    list = [];
                    links[variantId] = list;
                }

                list.Add(reader.GetGuid(1));
            }
        }

        var costs = new Dictionary<Guid, decimal>();
        if (includeCost)
        {
            await using var costCommand = connection.CreateCommand();
            costCommand.Transaction = transaction;
            costCommand.CommandText = """
                select c.variant_id, c.cost
                from variant_costs c
                join variants v on v.tenant_id = c.tenant_id and v.id = c.variant_id
                where v.tenant_id = @tenantId and v.product_id = @productId
                """;
            costCommand.Parameters.AddWithValue("@tenantId", _session.TenantId);
            costCommand.Parameters.AddWithValue("@productId", productId);

            await using var reader = await costCommand.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                costs[reader.GetGuid(0)] = reader.GetDecimal(1);
            }
        }

        var variants = new List<VariantRecord>();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            select id, sku, barcode, price, compare_at_price, is_active
            from variants
            where tenant_id = @tenantId and product_id = @productId
            order by sku
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@productId", productId);

        await using var variantReader = await command.ExecuteReaderAsync(cancellationToken);
        while (await variantReader.ReadAsync(cancellationToken))
        {
            var variantId = variantReader.GetGuid(0);
            variants.Add(new VariantRecord(
                variantId,
                productId,
                variantReader.GetString(1),
                variantReader.IsDBNull(2) ? null : variantReader.GetString(2),
                variantReader.GetDecimal(3),
                variantReader.IsDBNull(4) ? null : variantReader.GetDecimal(4),
                variantReader.GetBoolean(5),
                links.TryGetValue(variantId, out var ids) ? ids : [],
                costs.TryGetValue(variantId, out var cost) ? cost : null));
        }

        return variants;
    }

    private async Task<List<ImageRecord>> LoadImagesAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid productId,
        CancellationToken cancellationToken)
    {
        var images = new List<ImageRecord>();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            select id, object_key, sort, bytes, width, height
            from product_images
            where tenant_id = @tenantId and product_id = @productId
            order by sort, created_at
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@productId", productId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var key = reader.GetString(1);
            images.Add(new ImageRecord(
                reader.GetGuid(0), key, ImageUrl.For(key), reader.GetInt32(2), reader.GetInt64(3),
                reader.GetInt32(4), reader.GetInt32(5)));
        }

        return images;
    }

    private async Task<VariantRecord?> LoadVariantAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid variantId,
        bool includeCost,
        CancellationToken cancellationToken)
    {
        Guid productId;
        string sku;
        string? barcode;
        decimal price;
        decimal? compareAtPrice;
        bool isActive;

        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                select product_id, sku, barcode, price, compare_at_price, is_active
                from variants
                where tenant_id = @tenantId and id = @id
                """;
            command.Parameters.AddWithValue("@tenantId", _session.TenantId);
            command.Parameters.AddWithValue("@id", variantId);

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                return null;
            }

            productId = reader.GetGuid(0);
            sku = reader.GetString(1);
            barcode = reader.IsDBNull(2) ? null : reader.GetString(2);
            price = reader.GetDecimal(3);
            compareAtPrice = reader.IsDBNull(4) ? null : reader.GetDecimal(4);
            isActive = reader.GetBoolean(5);
        }

        var optionValueIds = new List<Guid>();
        await using (var linkCommand = connection.CreateCommand())
        {
            linkCommand.Transaction = transaction;
            linkCommand.CommandText = """
                select option_value_id from variant_option_values
                where tenant_id = @tenantId and variant_id = @id
                """;
            linkCommand.Parameters.AddWithValue("@tenantId", _session.TenantId);
            linkCommand.Parameters.AddWithValue("@id", variantId);

            await using var reader = await linkCommand.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                optionValueIds.Add(reader.GetGuid(0));
            }
        }

        decimal? cost = null;
        if (includeCost)
        {
            await using var costCommand = connection.CreateCommand();
            costCommand.Transaction = transaction;
            costCommand.CommandText = "select cost from variant_costs where tenant_id = @tenantId and variant_id = @id";
            costCommand.Parameters.AddWithValue("@tenantId", _session.TenantId);
            costCommand.Parameters.AddWithValue("@id", variantId);
            var value = await costCommand.ExecuteScalarAsync(cancellationToken);
            cost = value is decimal found ? found : null;
        }

        return new VariantRecord(variantId, productId, sku, barcode, price, compareAtPrice, isActive, optionValueIds, cost);
    }

    private async Task<(int Version, string Status)?> LockProductAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid productId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            select version, status from products
            where tenant_id = @tenantId and id = @id
            for update
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@id", productId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return (reader.GetInt32(0), reader.GetString(1));
    }

    private async Task<bool> SlugTakenAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string slug,
        Guid? exceptId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            select exists (
                select 1 from products
                where tenant_id = @tenantId and slug = @slug and (@exceptId::uuid is null or id <> @exceptId::uuid))
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@slug", slug);
        command.Parameters.AddWithValue("@exceptId", (object?)exceptId ?? DBNull.Value);
        return (bool)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    private async Task<bool> SkuTakenAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string sku,
        Guid? exceptId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            select exists (
                select 1 from variants
                where tenant_id = @tenantId and sku = @sku and (@exceptId::uuid is null or id <> @exceptId::uuid))
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@sku", sku);
        command.Parameters.AddWithValue("@exceptId", (object?)exceptId ?? DBNull.Value);
        return (bool)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    private async Task<bool> BarcodeTakenAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string barcode,
        Guid? exceptId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            select exists (
                select 1 from variants
                where tenant_id = @tenantId and barcode = @barcode and (@exceptId::uuid is null or id <> @exceptId::uuid))
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@barcode", barcode);
        command.Parameters.AddWithValue("@exceptId", (object?)exceptId ?? DBNull.Value);
        return (bool)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    private async Task<bool> CategoryExistsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid categoryId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "select exists (select 1 from categories where tenant_id = @tenantId and id = @id)";
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@id", categoryId);
        return (bool)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    private async Task AuditAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid actorUserId,
        string action,
        Guid targetId,
        object details,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            insert into audit_logs (tenant_id, actor_user_id, action, target_type, target_id, details)
            values (@tenantId, @actorUserId, @action, 'product', @targetId, @details::jsonb)
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@actorUserId", actorUserId);
        command.Parameters.AddWithValue("@action", action);
        command.Parameters.AddWithValue("@targetId", targetId);
        command.Parameters.AddWithValue("@details", System.Text.Json.JsonSerializer.Serialize(details));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static List<OptionInput> ToOptionInputs(List<OptionRecord> options) =>
        options
            .Select(option => new OptionInput(option.Name, option.Values.Select(value => value.Value).ToList()))
            .ToList();

    private static List<VariantInput> ToVariantInputs(List<VariantRecord> variants) =>
        variants
            .Select(variant => new VariantInput(
                variant.Id, variant.Sku, variant.Barcode, variant.Price, variant.CompareAtPrice,
                variant.IsActive, variant.OptionValueIds, null, variant.Cost))
            .ToList();

    /// <summary>
    /// The product's own variants as input, with every link turned into a position: which
    /// option of the product, and which of that option's values. A replace re-creates the
    /// options, so the ids it is about to write do not exist yet, and a position still says
    /// exactly which value of which option a variant picked.
    /// </summary>
    private static List<VariantInput> ToVariantInputsWithSelection(
        List<OptionRecord> options, List<VariantRecord> variants)
    {
        var ordered = options.OrderBy(option => option.Sort).ToList();

        return variants
            .Select(variant =>
            {
                var selection = new List<VariantSelection>();
                for (var optionIndex = 0; optionIndex < ordered.Count; optionIndex++)
                {
                    var values = ordered[optionIndex].Values.OrderBy(value => value.Sort).ToList();
                    var valueIndex = values.FindIndex(value => variant.OptionValueIds.Contains(value.Id));
                    if (valueIndex >= 0)
                    {
                        selection.Add(new VariantSelection(optionIndex, valueIndex));
                    }
                }

                return new VariantInput(
                    variant.Id, variant.Sku, variant.Barcode, variant.Price, variant.CompareAtPrice,
                    variant.IsActive,
                    variant.OptionValueIds,
                    selection.Count == variant.OptionValueIds.Count ? selection : null,
                    variant.Cost);
            })
            .ToList();
    }


    /// <summary>The cursor is the last row's (updated_at, id), opaque to the caller.</summary>
    private static string EncodeCursor(DateTime updatedAt, Guid id) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(
                $"{updatedAt.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture)}:{id}"))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static (DateTime? UpdatedAt, Guid? Id) DecodeCursor(string? cursor)
    {
        if (string.IsNullOrWhiteSpace(cursor))
        {
            return (null, null);
        }

        try
        {
            var padded = cursor.Replace('-', '+').Replace('_', '/');
            padded += new string('=', (4 - (padded.Length % 4)) % 4);
            var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(padded));
            var parts = decoded.Split(':');
            if (parts.Length == 2
                && long.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var ticks)
                && Guid.TryParse(parts[1], out var id))
            {
                return (new DateTime(ticks, DateTimeKind.Utc), id);
            }
        }
        catch (FormatException)
        {
            // A cursor we did not issue is a bad request, not a crash: start from the top
            // would silently repeat a page, so refuse it instead.
        }

        return (null, null);
    }

    private static Guid? ParseGuid(string? value) =>
        Guid.TryParse(value, out var id) ? id : null;
}
