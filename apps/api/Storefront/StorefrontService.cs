using System.Text.Json;
using Bdaey.Api.Catalog;
using Bdaey.Api.Identity;
using Bdaey.Api.Tenancy;
using Npgsql;

namespace Bdaey.Api.Storefront;

/// <summary>
/// What a guest can see, and the settings a shop edits.
///
/// Every read here is built from the catalog and the stock of the online branch, and every
/// type it returns is a storefront type: a product has a price and an availability flag,
/// never a cost and never a stock count. That is a property of the code, not of a caller's
/// care, which is what makes the anonymous surface safe to expose.
/// </summary>
public sealed class StorefrontService
{
    private readonly TenantSession _session;
    private readonly TenantDb _db;

    public StorefrontService(TenantSession session, TenantDb db)
    {
        _session = session;
        _db = db;
    }

    // ---- what a guest sees ----

    public Task<StoreProfileView> GetProfileAsync(CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) => await ProfileAsync(connection, transaction, ct),
            cancellationToken);

    public Task<StoreHomeView> GetHomeAsync(CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                var profile = await ProfileAsync(connection, transaction, ct);
                var sections = new List<StoreSectionView>();

                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    select id, kind, source, title, config::text
                    from home_sections
                    where tenant_id = @tenantId
                    order by sort, created_at
                    """;
                command.Parameters.AddWithValue("@tenantId", _session.TenantId);

                var raw = new List<(Guid Id, string Kind, string Source, string? Title, string Config)>();
                await using (var reader = await command.ExecuteReaderAsync(ct))
                {
                    while (await reader.ReadAsync(ct))
                    {
                        raw.Add((reader.GetGuid(0), reader.GetString(1), reader.GetString(2),
                            reader.IsDBNull(3) ? null : reader.GetString(3), reader.GetString(4)));
                    }
                }

                foreach (var section in raw)
                {
                    var products = section.Source switch
                    {
                        "manual" => await ManualSectionAsync(connection, transaction, section.Id, ct),
                        "best_sellers" => await BestSellersAsync(connection, transaction, ct),
                        "category" => await CategorySectionAsync(connection, transaction, section.Config, ct),
                        _ => [],
                    };

                    if (products.Count > 0)
                    {
                        sections.Add(new StoreSectionView(section.Kind, section.Title, products));
                    }
                }

                return new StoreHomeView(profile, sections);
            },
            cancellationToken);

    public Task<List<StoreCategoryView>> ListCategoriesAsync(CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                var categories = new List<StoreCategoryView>();
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    select c.id, c.parent_id, c.name_ar, c.name_en, c.slug, c.sort,
                           (select i.object_key
                              from products p
                              join product_images i on i.tenant_id = p.tenant_id and i.product_id = p.id
                             where p.tenant_id = c.tenant_id
                               and (p.category_id = c.id
                                    or p.category_id in (select ch.id from categories ch
                                                          where ch.tenant_id = c.tenant_id and ch.parent_id = c.id))
                             order by i.sort, i.created_at
                             limit 1)
                    from categories c
                    where c.tenant_id = @tenantId and c.is_active
                    order by c.parent_id nulls first, c.sort, c.name_ar
                    """;
                command.Parameters.AddWithValue("@tenantId", _session.TenantId);

                await using var reader = await command.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    categories.Add(new StoreCategoryView(
                        reader.GetGuid(0),
                        reader.IsDBNull(1) ? null : reader.GetGuid(1),
                        reader.GetString(2),
                        reader.IsDBNull(3) ? null : reader.GetString(3),
                        reader.GetString(4),
                        reader.GetInt32(5),
                        reader.IsDBNull(6) ? null : Catalog.ImageUrl.For(reader.GetString(6))));
                }

                return categories;
            },
            cancellationToken);

    public Task<StorePage> ListProductsAsync(
        string? search,
        Guid? categoryId,
        string? cursor,
        int limit,
        CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                var take = Math.Clamp(limit, 1, StorefrontRules.MaxPageSize);
                var offset = int.TryParse(cursor, out var parsed) && parsed > 0 ? parsed : 0;

                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    select p.id, p.slug, p.name_ar, p.name_en
                    from products p
                    where p.tenant_id = @tenantId and p.status = 'active'
                      and (@search::text is null
                           or p.name_ar ilike @search::text
                           or coalesce(p.name_en, '') ilike @search::text
                           or p.slug ilike @search::text)
                      and (@categoryId::uuid is null
                           or p.category_id = @categoryId::uuid
                           or p.category_id in (select c.id from categories c
                                                 where c.tenant_id = p.tenant_id
                                                   and c.parent_id = @categoryId::uuid))
                    order by p.updated_at desc, p.id
                    limit @take offset @offset
                    """;
                command.Parameters.AddWithValue("@tenantId", _session.TenantId);
                command.Parameters.AddWithValue("@search",
                    (object?)(string.IsNullOrWhiteSpace(search) ? null : $"%{search.Trim()}%") ?? DBNull.Value);
                command.Parameters.AddWithValue("@categoryId", (object?)categoryId ?? DBNull.Value);
                command.Parameters.AddWithValue("@take", take + 1);
                command.Parameters.AddWithValue("@offset", offset);

                var rows = new List<(Guid Id, string Slug, string NameAr, string? NameEn)>();
                await using (var reader = await command.ExecuteReaderAsync(ct))
                {
                    while (await reader.ReadAsync(ct))
                    {
                        rows.Add((reader.GetGuid(0), reader.GetString(1), reader.GetString(2),
                            reader.IsDBNull(3) ? null : reader.GetString(3)));
                    }
                }

                string? next = null;
                if (rows.Count > take)
                {
                    rows.RemoveAt(rows.Count - 1);
                    next = (offset + take).ToString(System.Globalization.CultureInfo.InvariantCulture);
                }

                var items = new List<StoreProductView>();
                foreach (var row in rows)
                {
                    var view = await ProductViewAsync(connection, transaction, row.Id, row.Slug, row.NameAr, row.NameEn, ct);
                    if (view is not null)
                    {
                        items.Add(view);
                    }
                }

                return new StorePage(items, next);
            },
            cancellationToken);

    public Task<StoreProductDetail?> GetProductAsync(string slug, CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                Guid id;
                Guid? categoryId;
                string nameAr, nameEn, slugValue, descriptionAr;
                string? descriptionEn;

                await using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText = """
                        select id, name_ar, coalesce(name_en, ''), slug, coalesce(description_ar, ''),
                               description_en, category_id
                        from products
                        where tenant_id = @tenantId and slug = @slug and status = 'active'
                        """;
                    command.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    command.Parameters.AddWithValue("@slug", CatalogRules.NormalizeSlug(slug));

                    await using var reader = await command.ExecuteReaderAsync(ct);
                    if (!await reader.ReadAsync(ct))
                    {
                        return null;
                    }

                    id = reader.GetGuid(0);
                    nameAr = reader.GetString(1);
                    nameEn = reader.GetString(2);
                    slugValue = reader.GetString(3);
                    descriptionAr = reader.GetString(4);
                    descriptionEn = reader.IsDBNull(5) ? null : reader.GetString(5);
                    categoryId = reader.IsDBNull(6) ? null : reader.GetGuid(6);
                }

                var variants = await VariantViewsAsync(connection, transaction, id, ct);
                var images = await ImageUrlsAsync(connection, transaction, id, ct);
                var options = await OptionViewsAsync(connection, transaction, id, ct);

                return new StoreProductDetail(
                    id, slugValue, nameAr, nameEn, descriptionAr, descriptionEn, variants, images, options,
                    categoryId);
            },
            cancellationToken);

    public Task<List<StoreZoneView>> ListZonesAsync(CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                var zones = new List<StoreZoneView>();
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    select governorate, fee from shipping_zones
                    where tenant_id = @tenantId and is_active
                    order by governorate
                    """;
                command.Parameters.AddWithValue("@tenantId", _session.TenantId);

                await using var reader = await command.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    zones.Add(new StoreZoneView(reader.GetString(0), reader.GetDecimal(1)));
                }

                return zones;
            },
            cancellationToken);

    /// <summary>
    /// Every zone the shop has, switched off ones included. The guest list is the active zones
    /// only, so this is the only read that can show an owner what they switched off.
    /// </summary>
    public Task<List<StaffZoneView>> ListStaffZonesAsync(CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                var zones = new List<StaffZoneView>();
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    select id, governorate, fee, is_active from shipping_zones
                    where tenant_id = @tenantId
                    order by governorate
                    """;
                command.Parameters.AddWithValue("@tenantId", _session.TenantId);

                await using var reader = await command.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    zones.Add(new StaffZoneView(
                        reader.GetGuid(0), reader.GetString(1), reader.GetDecimal(2), reader.GetBoolean(3)));
                }

                return zones;
            },
            cancellationToken);

    /// <summary>
    /// Deletes a zone outright. Switching one off hides it from customers and keeps it here; a
    /// zone the shop no longer delivers to at all is a row nobody needs, so this removes it.
    /// </summary>
    public Task<StoreResult<Guid>> DeleteZoneAsync(
        Guid id,
        Guid actorUserId,
        CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    delete from shipping_zones
                    where tenant_id = @tenantId and id = @id
                    returning governorate
                    """;
                command.Parameters.AddWithValue("@tenantId", _session.TenantId);
                command.Parameters.AddWithValue("@id", id);

                await using var reader = await command.ExecuteReaderAsync(ct);
                if (!await reader.ReadAsync(ct))
                {
                    return StoreResult<Guid>.NotFound("no zone with that id");
                }

                var governorate = reader.GetString(0);
                await reader.DisposeAsync();

                await AuditAsync(connection, transaction, actorUserId, AuditActions.ShippingZoneDeleted,
                    AuditTargets.Store, _session.TenantId, new { governorate }, ct);

                return StoreResult<Guid>.Ok(id);
            },
            cancellationToken);

    // ---- what a shop edits ----

    public Task<StoreResult<StoreProfileView>> UpdateProfileAsync(
        StoreProfileInput input,
        Guid actorUserId,
        CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                await EnsureProfileAsync(connection, transaction, ct);

                var name = CatalogRules.Trimmed(input.Name);
                if (name is not null && name.Length > 200)
                {
                    return StoreResult<StoreProfileView>.Rejected("name must be at most 200 characters");
                }

                var whatsapp = StorefrontRules.NormalizePhone(input.Whatsapp);
                if (whatsapp.Length > 0 && !StorefrontRules.IsValidPhone(whatsapp))
                {
                    return StoreResult<StoreProfileView>.Rejected("whatsapp must be an Egyptian mobile number");
                }

                await using var update = connection.CreateCommand();
                update.Transaction = transaction;
                update.CommandText = """
                    update store_profile
                    set name = coalesce(@name, name),
                        logo_key = coalesce(@logoKey, logo_key),
                        colors = coalesce(@colors::jsonb, colors),
                        whatsapp = coalesce(@whatsapp, whatsapp),
                        payment_instructions = coalesce(@instructions, payment_instructions),
                        return_policy = coalesce(@policy, return_policy),
                        pickup_enabled = coalesce(@pickup, pickup_enabled),
                        updated_at = now()
                    where tenant_id = @tenantId
                    """;
                update.Parameters.AddWithValue("@tenantId", _session.TenantId);
                update.Parameters.AddWithValue("@name", (object?)name ?? DBNull.Value);
                update.Parameters.AddWithValue("@logoKey", (object?)CatalogRules.Trimmed(input.LogoKey) ?? DBNull.Value);
                // A palette that would not read is refused here, not corrected on the way to the
                // screen: the owner is told which two colours clash while they are still choosing.
                if (input.Colors is { } picked)
                {
                    var refusal = StorePalette.Validate(picked);
                    if (refusal is not null)
                    {
                        return StoreResult<StoreProfileView>.Rejected(refusal);
                    }
                }

                update.Parameters.AddWithValue("@colors", (object?)(input.Colors?.GetRawText()) ?? DBNull.Value);
                update.Parameters.AddWithValue("@whatsapp", (object?)(whatsapp.Length == 0 ? null : whatsapp) ?? DBNull.Value);
                update.Parameters.AddWithValue("@instructions", (object?)CatalogRules.Trimmed(input.PaymentInstructions) ?? DBNull.Value);
                update.Parameters.AddWithValue("@policy", (object?)CatalogRules.Trimmed(input.ReturnPolicy) ?? DBNull.Value);
                update.Parameters.AddWithValue("@pickup", (object?)input.PickupEnabled ?? DBNull.Value);
                await update.ExecuteNonQueryAsync(ct);

                await AuditAsync(connection, transaction, actorUserId, AuditActions.StoreProfileUpdated,
                    AuditTargets.Store, _session.TenantId, new { name }, ct);

                return StoreResult<StoreProfileView>.Ok(await ProfileAsync(connection, transaction, ct));
            },
            cancellationToken);

    public Task<StoreResult<List<StoreSectionView>>> ReplaceSectionsAsync(
        List<HomeSectionInput> sections,
        Guid actorUserId,
        CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                if (sections.Count > 20)
                {
                    return StoreResult<List<StoreSectionView>>.Rejected("a home page has at most 20 sections");
                }

                foreach (var section in sections)
                {
                    if (section.Kind is not ("horizontal" or "grid"))
                    {
                        return StoreResult<List<StoreSectionView>>.Rejected("kind must be horizontal or grid");
                    }

                    if (section.Source is not ("manual" or "best_sellers" or "category"))
                    {
                        return StoreResult<List<StoreSectionView>>.Rejected(
                            "source must be manual, best_sellers or category");
                    }

                    if (section.Source == "category" && section.Config is null)
                    {
                        return StoreResult<List<StoreSectionView>>.Rejected("a category section needs a config");
                    }
                }

                await using (var clear = connection.CreateCommand())
                {
                    clear.Transaction = transaction;
                    clear.CommandText = "delete from home_sections where tenant_id = @tenantId";
                    clear.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    await clear.ExecuteNonQueryAsync(ct);
                }

                for (var index = 0; index < sections.Count; index++)
                {
                    var section = sections[index];
                    var id = Guid.NewGuid();
                    await using (var insert = connection.CreateCommand())
                    {
                        insert.Transaction = transaction;
                        insert.CommandText = """
                            insert into home_sections (tenant_id, id, kind, source, title, sort, config)
                            values (@tenantId, @id, @kind, @source, @title, @sort, @config::jsonb)
                            """;
                        insert.Parameters.AddWithValue("@tenantId", _session.TenantId);
                        insert.Parameters.AddWithValue("@id", id);
                        insert.Parameters.AddWithValue("@kind", section.Kind!);
                        insert.Parameters.AddWithValue("@source", section.Source!);
                        insert.Parameters.AddWithValue("@title", (object?)CatalogRules.Trimmed(section.Title) ?? DBNull.Value);
                        insert.Parameters.AddWithValue("@sort", section.Sort ?? index);
                        insert.Parameters.AddWithValue("@config", section.Config?.GetRawText() ?? "{}");
                        await insert.ExecuteNonQueryAsync(ct);
                    }

                    foreach (var (productId, sort) in (section.ProductIds ?? []).Select((p, i) => (p, i)))
                    {
                        await using var item = connection.CreateCommand();
                        item.Transaction = transaction;
                        item.CommandText = """
                            insert into home_section_items (tenant_id, section_id, product_id, sort)
                            values (@tenantId, @sectionId, @productId, @sort)
                            on conflict do nothing
                            """;
                        item.Parameters.AddWithValue("@tenantId", _session.TenantId);
                        item.Parameters.AddWithValue("@sectionId", id);
                        item.Parameters.AddWithValue("@productId", productId);
                        item.Parameters.AddWithValue("@sort", sort);
                        await item.ExecuteNonQueryAsync(ct);
                    }
                }

                await AuditAsync(connection, transaction, actorUserId, AuditActions.StoreSectionsUpdated,
                    AuditTargets.Store, _session.TenantId, new { sections = sections.Count }, ct);

                return StoreResult<List<StoreSectionView>>.Ok([]);
            },
            cancellationToken);

    public Task<StoreResult<StoreZoneView>> UpsertZoneAsync(
        ShippingZoneInput input,
        Guid actorUserId,
        CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                var governorate = CatalogRules.Trimmed(input.Governorate);
                if (governorate is null || governorate.Length > 120)
                {
                    return StoreResult<StoreZoneView>.Rejected("governorate is required");
                }

                if (input.Fee is not { } fee || fee < 0)
                {
                    return StoreResult<StoreZoneView>.Rejected("fee must be zero or more");
                }

                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    insert into shipping_zones (tenant_id, id, governorate, fee, is_active)
                    values (@tenantId, @id, @governorate, @fee, @isActive)
                    on conflict (tenant_id, governorate)
                    do update set fee = excluded.fee, is_active = excluded.is_active
                    returning id, governorate, fee, is_active
                    """;
                command.Parameters.AddWithValue("@tenantId", _session.TenantId);
                command.Parameters.AddWithValue("@id", input.Id ?? Guid.NewGuid());
                command.Parameters.AddWithValue("@governorate", governorate);
                command.Parameters.AddWithValue("@fee", fee);
                command.Parameters.AddWithValue("@isActive", input.IsActive ?? true);

                await using var reader = await command.ExecuteReaderAsync(ct);
                await reader.ReadAsync(ct);
                var zone = new StoreZoneView(reader.GetString(1), reader.GetDecimal(2));
                await reader.DisposeAsync();

                await AuditAsync(connection, transaction, actorUserId, AuditActions.ShippingZoneUpdated,
                    AuditTargets.Store, _session.TenantId, new { governorate, fee }, ct);

                return StoreResult<StoreZoneView>.Ok(zone);
            },
            cancellationToken);

    public Task<StoreResult<string>> BlockPhoneAsync(
        BlockedPhoneInput input,
        Guid actorUserId,
        CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                var phone = StorefrontRules.NormalizePhone(input.Phone);
                if (!StorefrontRules.IsValidPhone(phone))
                {
                    return StoreResult<string>.Rejected("phone must be an Egyptian mobile number");
                }

                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    insert into blocked_phones (tenant_id, phone, reason)
                    values (@tenantId, @phone, @reason)
                    on conflict (tenant_id, phone) do update set reason = excluded.reason
                    """;
                command.Parameters.AddWithValue("@tenantId", _session.TenantId);
                command.Parameters.AddWithValue("@phone", phone);
                command.Parameters.AddWithValue("@reason", (object?)CatalogRules.Trimmed(input.Reason) ?? DBNull.Value);
                await command.ExecuteNonQueryAsync(ct);

                await AuditAsync(connection, transaction, actorUserId, AuditActions.PhoneBlocked,
                    AuditTargets.Store, _session.TenantId, new { phone }, ct);

                return StoreResult<string>.Ok(phone);
            },
            cancellationToken);

    public Task<StoreResult<string>> UnblockPhoneAsync(
        string phone,
        Guid actorUserId,
        CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                var normalized = StorefrontRules.NormalizePhone(phone);
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = "delete from blocked_phones where tenant_id = @tenantId and phone = @phone";
                command.Parameters.AddWithValue("@tenantId", _session.TenantId);
                command.Parameters.AddWithValue("@phone", normalized);
                if (await command.ExecuteNonQueryAsync(ct) == 0)
                {
                    return StoreResult<string>.NotFound("that phone is not blocked");
                }

                await AuditAsync(connection, transaction, actorUserId, AuditActions.PhoneUnblocked,
                    AuditTargets.Store, _session.TenantId, new { phone = normalized }, ct);
                return StoreResult<string>.Ok(normalized);
            },
            cancellationToken);

    public Task<List<string>> ListBlockedPhonesAsync(CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                var phones = new List<string>();
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = "select phone from blocked_phones where tenant_id = @tenantId order by phone";
                command.Parameters.AddWithValue("@tenantId", _session.TenantId);

                await using var reader = await command.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    phones.Add(reader.GetString(0));
                }

                return phones;
            },
            cancellationToken);

    // ---- helpers ----

    /// <summary>
    /// The shop's profile. A shop that has never opened its settings has no row yet, and reads
    /// never create one: every read here runs in a read-only transaction. The row is written the
    /// first time the owner saves the settings, or by the migration for the tenants that existed
    /// when the storefront did.
    ///
    /// A shop with no row still has a name - the tenant's - so the read falls back to it rather
    /// than showing a blank heading to every visitor until the owner happens to save once. Only
    /// the name falls back: every other column is the shop's own, and its absence means the
    /// defaults the view already carries.
    /// </summary>
    private async Task<StoreProfileView> ProfileAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            select coalesce(p.name, t.name),
                   p.logo_key,
                   coalesce(p.colors::text, '{}'),
                   p.whatsapp,
                   p.payment_instructions,
                   p.return_policy,
                   coalesce(p.pickup_enabled, false)
            from tenants t
            left join store_profile p on p.tenant_id = t.id
            where t.id = @tenantId
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return new StoreProfileView(
                string.Empty, null, JsonDocument.Parse("{}").RootElement.Clone(), null, null, null, false,
                StorePalette.Default,
                StoreFaceView.Empty);
        }

        // The stored document is the owner's picks; the palette beside it is what the storefront
        // renders, with the values that decide readability computed from theirs.
        var colors = JsonDocument.Parse(reader.GetString(2)).RootElement.Clone();

        // Every column is copied out before the reader closes: one command at a time on one
        // connection, and the face is the second command.
        var name = reader.GetString(0);
        var logoKey = reader.IsDBNull(1) ? null : reader.GetString(1);
        var whatsapp = reader.IsDBNull(3) ? null : reader.GetString(3);
        var paymentInstructions = reader.IsDBNull(4) ? null : reader.GetString(4);
        var returnPolicy = reader.IsDBNull(5) ? null : reader.GetString(5);
        var pickupEnabled = reader.GetBoolean(6);

        await reader.DisposeAsync();
        var face = await StoreFaceStore.ReadInAsync(connection, transaction, cancellationToken);

        return new StoreProfileView(
            name,
            logoKey,
            colors,
            whatsapp,
            paymentInstructions,
            returnPolicy,
            pickupEnabled,
            StorePalette.From(colors),
            face);
    }

    /// <summary>
    /// The row a write path needs before it can update it, named after the tenant. Only
    /// called from a write transaction: a read must never try to insert.
    /// </summary>
    private async Task EnsureProfileAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        await using var ensure = connection.CreateCommand();
        ensure.Transaction = transaction;
        ensure.CommandText = """
            insert into store_profile (tenant_id, name, colors)
            select @tenantId, t.name, '{}'::jsonb from tenants t where t.id = @tenantId
            on conflict (tenant_id) do nothing
            """;
        ensure.Parameters.AddWithValue("@tenantId", _session.TenantId);
        await ensure.ExecuteNonQueryAsync(cancellationToken);
    }


    private async Task<StoreProductView?> ProductViewAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid productId,
        string slug,
        string nameAr,
        string? nameEn,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            select min(v.price), min(v.compare_at_price),
                   coalesce(bool_or(v.is_active and coalesce(s.on_hand - s.reserved - b.safety_reserve, 0) > 0), false),
                   (select i.object_key from product_images i
                     where i.tenant_id = @tenantId and i.product_id = @productId
                     order by i.sort, i.created_at limit 1),
                   (select i.object_key from product_images i
                     where i.tenant_id = @tenantId and i.product_id = @productId
                     order by i.sort, i.created_at offset 1 limit 1),
                   (select p.description_ar from products p
                     where p.tenant_id = @tenantId and p.id = @productId),
                   coalesce((select array_agg(ov.value order by ov.sort)
                               from product_options po
                               join product_option_values ov
                                 on ov.tenant_id = po.tenant_id and ov.option_id = po.id
                              where po.tenant_id = @tenantId and po.product_id = @productId
                                and po.sort = (select min(sort) from product_options
                                                where tenant_id = @tenantId and product_id = @productId)), '{}')
            from variants v
            left join branches b on b.tenant_id = v.tenant_id and b.is_online and b.is_active
            left join stock s on s.tenant_id = v.tenant_id and s.variant_id = v.id and s.branch_id = b.id
            where v.tenant_id = @tenantId and v.product_id = @productId and v.is_active
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@productId", productId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken) || reader.IsDBNull(0))
        {
            return null;
        }

        return new StoreProductView(
            productId,
            slug,
            nameAr,
            nameEn,
            reader.GetDecimal(0),
            reader.IsDBNull(1) ? null : reader.GetDecimal(1),
            reader.GetBoolean(2),
            reader.IsDBNull(3) ? null : Catalog.ImageUrl.For(reader.GetString(3)),
            reader.IsDBNull(4) ? null : Catalog.ImageUrl.For(reader.GetString(4)),
            reader.IsDBNull(5) ? null : reader.GetString(5),
            reader.GetFieldValue<string[]>(6).ToList());
    }

    private async Task<List<StoreProductView>> ManualSectionAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid sectionId,
        CancellationToken cancellationToken)
    {
        var products = new List<StoreProductView>();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            select p.id, p.slug, p.name_ar, p.name_en
            from home_section_items i
            join products p on p.tenant_id = i.tenant_id and p.id = i.product_id
            where i.tenant_id = @tenantId and i.section_id = @sectionId and p.status = 'active'
            order by i.sort, p.name_ar
            limit 24
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@sectionId", sectionId);

        var rows = new List<(Guid Id, string Slug, string NameAr, string? NameEn)>();
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                rows.Add((reader.GetGuid(0), reader.GetString(1), reader.GetString(2),
                    reader.IsDBNull(3) ? null : reader.GetString(3)));
            }
        }

        foreach (var row in rows)
        {
            var view = await ProductViewAsync(connection, transaction, row.Id, row.Slug, row.NameAr, row.NameEn, cancellationToken);
            if (view is not null)
            {
                products.Add(view);
            }
        }

        return products;
    }

    /// <summary>
    /// What actually sold. Only shipped and delivered orders count: an order that was
    /// cancelled or is still pending says nothing about what people like.
    /// </summary>
    private async Task<List<StoreProductView>> BestSellersAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        var products = new List<StoreProductView>();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            select p.id, p.slug, p.name_ar, p.name_en
            from products p
            join variants v on v.tenant_id = p.tenant_id and v.product_id = p.id
            join order_items oi on oi.tenant_id = v.tenant_id and oi.variant_id = v.id
            join orders o on o.tenant_id = oi.tenant_id and o.id = oi.order_id
            where p.tenant_id = @tenantId and p.status = 'active'
              and o.status in ('shipped', 'delivered')
            group by p.id, p.slug, p.name_ar, p.name_en
            order by sum(oi.quantity) desc, p.name_ar
            limit 12
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);

        var rows = new List<(Guid Id, string Slug, string NameAr, string? NameEn)>();
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                rows.Add((reader.GetGuid(0), reader.GetString(1), reader.GetString(2),
                    reader.IsDBNull(3) ? null : reader.GetString(3)));
            }
        }

        foreach (var row in rows)
        {
            var view = await ProductViewAsync(connection, transaction, row.Id, row.Slug, row.NameAr, row.NameEn, cancellationToken);
            if (view is not null)
            {
                products.Add(view);
            }
        }

        return products;
    }

    private async Task<List<StoreProductView>> CategorySectionAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string config,
        CancellationToken cancellationToken)
    {
        Guid? categoryId = null;
        try
        {
            using var document = JsonDocument.Parse(config);
            if (document.RootElement.TryGetProperty("categoryId", out var value)
                && value.ValueKind == JsonValueKind.String
                && Guid.TryParse(value.GetString(), out var parsed))
            {
                categoryId = parsed;
            }
        }
        catch (JsonException)
        {
            return [];
        }

        if (categoryId is null)
        {
            return [];
        }

        var products = new List<StoreProductView>();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            select p.id, p.slug, p.name_ar, p.name_en
            from products p
            where p.tenant_id = @tenantId and p.status = 'active'
              and (p.category_id = @categoryId
                   or p.category_id in (select c.id from categories c
                                         where c.tenant_id = p.tenant_id and c.parent_id = @categoryId))
            order by p.updated_at desc
            limit 24
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@categoryId", categoryId.Value);

        var rows = new List<(Guid Id, string Slug, string NameAr, string? NameEn)>();
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                rows.Add((reader.GetGuid(0), reader.GetString(1), reader.GetString(2),
                    reader.IsDBNull(3) ? null : reader.GetString(3)));
            }
        }

        foreach (var row in rows)
        {
            var view = await ProductViewAsync(connection, transaction, row.Id, row.Slug, row.NameAr, row.NameEn, cancellationToken);
            if (view is not null)
            {
                products.Add(view);
            }
        }

        return products;
    }

    private async Task<List<StoreVariantView>> VariantViewsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid productId,
        CancellationToken cancellationToken)
    {
        var variants = new List<StoreVariantView>();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            select v.id, v.sku, v.price, v.compare_at_price,
                   coalesce(s.on_hand - s.reserved - b.safety_reserve, 0) > 0,
                   coalesce((select string_agg(ov.value, ' / ' order by o.sort)
                              from variant_option_values l
                              join product_option_values ov on ov.tenant_id = l.tenant_id and ov.id = l.option_value_id
                              join product_options o on o.tenant_id = ov.tenant_id and o.id = ov.option_id
                              where l.tenant_id = v.tenant_id and l.variant_id = v.id), '')
            from variants v
            left join branches b on b.tenant_id = v.tenant_id and b.is_online and b.is_active
            left join stock s on s.tenant_id = v.tenant_id and s.variant_id = v.id and s.branch_id = b.id
            where v.tenant_id = @tenantId and v.product_id = @productId and v.is_active
            order by v.price, v.sku
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@productId", productId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            variants.Add(new StoreVariantView(
                reader.GetGuid(0),
                reader.GetString(1),
                reader.GetDecimal(2),
                reader.IsDBNull(3) ? null : reader.GetDecimal(3),
                reader.GetBoolean(4),
                reader.GetString(5).Split(" / ", StringSplitOptions.RemoveEmptyEntries).ToList()));
        }

        return variants;
    }

    private async Task<List<string>> ImageUrlsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid productId,
        CancellationToken cancellationToken)
    {
        var images = new List<string>();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            select object_key from product_images
            where tenant_id = @tenantId and product_id = @productId
            order by sort, created_at
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@productId", productId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            images.Add(Catalog.ImageUrl.For(reader.GetString(0)));
        }

        return images;
    }

    private async Task<List<StoreOptionView>> OptionViewsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid productId,
        CancellationToken cancellationToken)
    {
        var options = new List<StoreOptionView>();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            select o.name, ov.value
            from product_options o
            join product_option_values ov on ov.tenant_id = o.tenant_id and ov.option_id = o.id
            where o.tenant_id = @tenantId and o.product_id = @productId
            order by o.sort, ov.sort
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@productId", productId);

        var values = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var order = new List<string>();
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                var name = reader.GetString(0);
                if (!values.TryGetValue(name, out var list))
                {
                    list = [];
                    values[name] = list;
                    order.Add(name);
                }

                list.Add(reader.GetString(1));
            }
        }

        foreach (var name in order)
        {
            options.Add(new StoreOptionView(name, values[name]));
        }

        return options;
    }

    private async Task AuditAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid actorUserId,
        string action,
        string targetType,
        Guid targetId,
        object details,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            insert into audit_logs (tenant_id, actor_user_id, action, target_type, target_id, details)
            values (@tenantId, @actorUserId, @action, @targetType, @targetId, @details::jsonb)
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@actorUserId", actorUserId);
        command.Parameters.AddWithValue("@action", action);
        command.Parameters.AddWithValue("@targetType", targetType);
        command.Parameters.AddWithValue("@targetId", targetId);
        command.Parameters.AddWithValue("@details", JsonSerializer.Serialize(details));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
