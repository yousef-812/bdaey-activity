using Bdaey.Api.Tenancy;
using Npgsql;

namespace Bdaey.Api.Catalog;

/// <summary>
/// Categories. They are two levels deep at most, and they are never deleted: a category
/// that is no longer used is deactivated, so a product that pointed at it keeps pointing
/// at something a person can still read.
/// </summary>
public sealed class CategoryStore
{
    private readonly TenantSession _session;
    private readonly TenantDb _db;

    public CategoryStore(TenantSession session, TenantDb db)
    {
        _session = session;
        _db = db;
    }

    public Task<List<CategoryRecord>> ListAsync(CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                var flat = new List<CategoryRecord>();
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    select id, parent_id, name_ar, name_en, slug, sort, is_active
                    from categories
                    where tenant_id = @tenantId
                    order by parent_id nulls first, sort, name_ar
                    """;
                command.Parameters.AddWithValue("@tenantId", _session.TenantId);

                await using (var reader = await command.ExecuteReaderAsync(ct))
                {
                    while (await reader.ReadAsync(ct))
                    {
                        flat.Add(new CategoryRecord(
                            reader.GetGuid(0),
                            reader.IsDBNull(1) ? null : reader.GetGuid(1),
                            reader.GetString(2),
                            reader.IsDBNull(3) ? null : reader.GetString(3),
                            reader.GetString(4),
                            reader.GetInt32(5),
                            reader.GetBoolean(6),
                            []));
                    }
                }

                return BuildTree(flat);
            },
            cancellationToken);

    public Task<CatalogWriteResult<CategoryRecord>> CreateAsync(
        CategoryInput input,
        CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                var problem = Validate(input, requireName: true);
                if (problem is not null)
                {
                    return CatalogWriteResult<CategoryRecord>.Rejected(problem);
                }

                var slug = CatalogRules.NormalizeSlug(input.Slug);
                if (await SlugTakenAsync(connection, transaction, slug, null, ct))
                {
                    return CatalogWriteResult<CategoryRecord>.Conflict("a category with that slug already exists");
                }

                if (input.ParentId is { } parentId)
                {
                    var parentProblem = await CheckParentAsync(connection, transaction, parentId, ct);
                    if (parentProblem is not null)
                    {
                        return CatalogWriteResult<CategoryRecord>.Rejected(parentProblem);
                    }
                }

                await using var insert = connection.CreateCommand();
                insert.Transaction = transaction;
                insert.CommandText = """
                    insert into categories (tenant_id, parent_id, name_ar, name_en, slug, sort, is_active)
                    values (@tenantId, @parentId, @nameAr, @nameEn, @slug, @sort, @isActive)
                    returning id, parent_id, name_ar, name_en, slug, sort, is_active
                    """;
                insert.Parameters.AddWithValue("@tenantId", _session.TenantId);
                insert.Parameters.AddWithValue("@parentId", (object?)input.ParentId ?? DBNull.Value);
                insert.Parameters.AddWithValue("@nameAr", CatalogRules.Trimmed(input.NameAr)!);
                insert.Parameters.AddWithValue("@nameEn", (object?)CatalogRules.Trimmed(input.NameEn) ?? DBNull.Value);
                insert.Parameters.AddWithValue("@slug", slug);
                insert.Parameters.AddWithValue("@sort", input.Sort ?? 0);
                insert.Parameters.AddWithValue("@isActive", input.IsActive ?? true);

                await using var reader = await insert.ExecuteReaderAsync(ct);
                await reader.ReadAsync(ct);
                var created = Read(reader, []);
                await reader.DisposeAsync();

                return CatalogWriteResult<CategoryRecord>.Ok(created);
            },
            cancellationToken);

    public Task<CatalogWriteResult<CategoryRecord>> UpdateAsync(
        Guid id,
        CategoryInput input,
        CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                var problem = Validate(input, requireName: false);
                if (problem is not null)
                {
                    return CatalogWriteResult<CategoryRecord>.Rejected(problem);
                }

                var existing = await LoadAsync(connection, transaction, id, ct);
                if (existing is null)
                {
                    return CatalogWriteResult<CategoryRecord>.NotFound("no such category");
                }

                var slug = input.Slug is null ? existing.Slug : CatalogRules.NormalizeSlug(input.Slug);
                if (input.Slug is not null && await SlugTakenAsync(connection, transaction, slug, id, ct))
                {
                    return CatalogWriteResult<CategoryRecord>.Conflict("a category with that slug already exists");
                }

                if (input.ParentId is { } parentId)
                {
                    if (parentId == id)
                    {
                        return CatalogWriteResult<CategoryRecord>.Rejected("a category cannot be its own parent");
                    }

                    var parentProblem = await CheckParentAsync(connection, transaction, parentId, ct);
                    if (parentProblem is not null)
                    {
                        return CatalogWriteResult<CategoryRecord>.Rejected(parentProblem);
                    }

                    // Two levels: a category that has children cannot itself get a parent.
                    if (await HasChildrenAsync(connection, transaction, id, ct))
                    {
                        return CatalogWriteResult<CategoryRecord>.Rejected(
                            "a category with subcategories cannot be moved under another category");
                    }
                }

                await using var update = connection.CreateCommand();
                update.Transaction = transaction;
                update.CommandText = """
                    update categories
                    set parent_id = @parentId,
                        name_ar = coalesce(@nameAr, name_ar),
                        name_en = coalesce(@nameEn, name_en),
                        slug = @slug,
                        sort = coalesce(@sort, sort),
                        is_active = coalesce(@isActive, is_active)
                    where tenant_id = @tenantId and id = @id
                    returning id, parent_id, name_ar, name_en, slug, sort, is_active
                    """;
                update.Parameters.AddWithValue("@tenantId", _session.TenantId);
                update.Parameters.AddWithValue("@id", id);
                update.Parameters.AddWithValue("@parentId", (object?)(input.ParentId ?? existing.ParentId) ?? DBNull.Value);
                update.Parameters.AddWithValue("@nameAr", (object?)CatalogRules.Trimmed(input.NameAr) ?? DBNull.Value);
                update.Parameters.AddWithValue("@nameEn", (object?)CatalogRules.Trimmed(input.NameEn) ?? DBNull.Value);
                update.Parameters.AddWithValue("@slug", slug);
                update.Parameters.AddWithValue("@sort", (object?)input.Sort ?? DBNull.Value);
                update.Parameters.AddWithValue("@isActive", (object?)input.IsActive ?? DBNull.Value);

                await using var reader = await update.ExecuteReaderAsync(ct);
                await reader.ReadAsync(ct);
                var updated = Read(reader, []);
                await reader.DisposeAsync();

                return CatalogWriteResult<CategoryRecord>.Ok(updated);
            },
            cancellationToken);

    private static string? Validate(CategoryInput input, bool requireName)
    {
        if (requireName || input.NameAr is not null)
        {
            if (CatalogRules.CheckName(input.NameAr, "nameAr") is { } nameProblem)
            {
                return nameProblem;
            }
        }

        if (input.NameEn is not null && CatalogRules.CheckOptional(input.NameEn, CatalogRules.MaxNameLength, "nameEn") is { } enProblem)
        {
            return enProblem;
        }

        if (input.Slug is not null && !CatalogRules.IsValidSlug(CatalogRules.NormalizeSlug(input.Slug)))
        {
            return "slug must be lowercase letters, digits and hyphens";
        }

        if (requireName && input.Slug is null)
        {
            return "slug is required";
        }

        return null;
    }

    private async Task<string?> CheckParentAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid parentId,
        CancellationToken cancellationToken)
    {
        var parent = await LoadAsync(connection, transaction, parentId, cancellationToken);
        if (parent is null)
        {
            return "no such parent category";
        }

        return parent.ParentId is null ? null : "a subcategory cannot have subcategories of its own";
    }

    private async Task<bool> HasChildrenAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid id,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "select exists (select 1 from categories where tenant_id = @tenantId and parent_id = @id)";
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@id", id);
        return (bool)(await command.ExecuteScalarAsync(cancellationToken))!;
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
                select 1 from categories
                where tenant_id = @tenantId and slug = @slug and (@exceptId::uuid is null or id <> @exceptId::uuid))
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@slug", slug);
        command.Parameters.AddWithValue("@exceptId", (object?)exceptId ?? DBNull.Value);
        return (bool)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    private async Task<CategoryRecord?> LoadAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid id,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            select id, parent_id, name_ar, name_en, slug, sort, is_active
            from categories
            where tenant_id = @tenantId and id = @id
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@id", id);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return Read(reader, []);
    }

    private static CategoryRecord Read(NpgsqlDataReader reader, List<CategoryRecord> children) =>
        new(
            reader.GetGuid(0),
            reader.IsDBNull(1) ? null : reader.GetGuid(1),
            reader.GetString(2),
            reader.IsDBNull(3) ? null : reader.GetString(3),
            reader.GetString(4),
            reader.GetInt32(5),
            reader.GetBoolean(6),
            children);

    private static List<CategoryRecord> BuildTree(List<CategoryRecord> flat)
    {
        var roots = new List<CategoryRecord>();
        var byParent = flat
            .Where(category => category.ParentId is not null)
            .GroupBy(category => category.ParentId!.Value)
            .ToDictionary(group => group.Key, group => group.ToList());

        foreach (var root in flat.Where(category => category.ParentId is null))
        {
            var children = byParent.TryGetValue(root.Id, out var found) ? found : [];
            roots.Add(root with { Children = children });
        }

        return roots;
    }
}
