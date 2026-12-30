using System.Text.Json;
using System.Text.Json.Serialization;
using Bdaey.Api.Catalog;
using Bdaey.Api.Identity;
using Bdaey.Api.Tenancy;
using Npgsql;

namespace Bdaey.Api.Storefront;

/// <summary>
/// Where a shop's face is kept: one row per block in tenant_settings, the tenant's key/value
/// table. A block that has never been set is simply absent, so a shop that sets nothing reads
/// back as the empty face rather than as a missing row, and no migration is needed to add a
/// block later.
/// </summary>
public sealed class StoreFaceStore
{
    public const string AnnouncementKey = "storefront.announcement";

    public const string HeroKey = "storefront.hero";

    public const string EditorialKey = "storefront.editorial";

    public const string TrustKey = "storefront.trust";

    public const string SocialKey = "storefront.social";

    public const string DeliveryKey = "storefront.delivery";

    private static readonly string[] Keys =
    [
        AnnouncementKey, HeroKey, EditorialKey, TrustKey, SocialKey, DeliveryKey,
    ];

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly TenantSession _session;

    private readonly TenantDb _db;

    public StoreFaceStore(TenantSession session, TenantDb db)
    {
        _session = session;
        _db = db;
    }

    public Task<StoreFaceView> ReadAsync(CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) => await ReadInAsync(connection, transaction, ct),
            cancellationToken);

    /// <summary>
    /// Saves the blocks that were sent and leaves the rest alone: a shop that changes its hero
    /// must not lose its trust strip because the dashboard did not send it back.
    /// </summary>
    public Task<StoreResult<StoreFaceView>> WriteAsync(
        StoreFaceInput input,
        Guid actorUserId,
        CancellationToken cancellationToken)
    {
        var refusals = StoreFaceRules.Validate(input);
        if (refusals.Count > 0)
        {
            // Nothing is written: a document that breaks one rule is refused whole, so the shop
            // never ends up with half of a change saved and the rest rejected.
            return Task.FromResult(StoreResult<StoreFaceView>.Rejected(string.Join(" ", refusals)));
        }

        return _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                if (input.Announcement is { } announcement)
                {
                    await SaveAsync(
                        connection,
                        transaction,
                        AnnouncementKey,
                        new AnnouncementSettings(announcement.Text, announcement.Enabled ?? false),
                        ct);
                }

                if (input.Hero is { } hero)
                {
                    await SaveAsync(
                        connection,
                        transaction,
                        HeroKey,
                        new HeroSettings(hero.ImageKey, hero.Line, hero.ButtonLabel, hero.ButtonHref),
                        ct);
                }

                if (input.Editorial is { } editorial)
                {
                    await SaveAsync(
                        connection,
                        transaction,
                        EditorialKey,
                        new EditorialSettings(editorial.ImageKey, editorial.Heading, editorial.Body),
                        ct);
                }

                if (input.Trust is { } trust && trust.Lines is { } lines)
                {
                    await SaveAsync(connection, transaction, TrustKey, new TrustSettings(lines), ct);
                }

                if (input.Social is { } social)
                {
                    await SaveAsync(connection, transaction, SocialKey, new SocialSettings(social.Instagram), ct);
                }

                if (input.Delivery is { } delivery)
                {
                    await SaveAsync(connection, transaction, DeliveryKey, new DeliverySettings(delivery.Estimate), ct);
                }

                await AuditAsync(connection, transaction, actorUserId, ct);
                return StoreResult<StoreFaceView>.Ok(await ReadInAsync(connection, transaction, ct));
            },
            cancellationToken);
    }

    /// <summary>
    /// The face as a caller already inside a tenant transaction reads it, so the profile and the
    /// face come from one connection and one transaction rather than two round trips.
    /// </summary>
    public static async Task<StoreFaceView> ReadInAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            select key, value::text
            from tenant_settings
            where key = any(@keys)
            """;
        command.Parameters.AddWithValue("@keys", Keys);

        var stored = new Dictionary<string, string>(StringComparer.Ordinal);
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                stored[reader.GetString(0)] = reader.GetString(1);
            }
        }

        // A stored block that cannot be read is treated as absent rather than as an error: a
        // shop's page must render even if a document was written by an older build.
        var hero = Read<HeroSettings>(stored, HeroKey) ?? HeroSettings.Empty;
        if (hero.ImageKey is { Length: > 0 } heroKey)
        {
            hero = hero with { ImageUrl = ImageUrl.For(heroKey) };
        }

        var editorial = Read<EditorialSettings>(stored, EditorialKey) ?? EditorialSettings.Empty;
        if (editorial.ImageKey is { Length: > 0 } editorialKey)
        {
            editorial = editorial with { ImageUrl = ImageUrl.For(editorialKey) };
        }

        return new StoreFaceView(
            Read<AnnouncementSettings>(stored, AnnouncementKey) ?? AnnouncementSettings.Empty,
            hero,
            editorial,
            Read<TrustSettings>(stored, TrustKey) ?? TrustSettings.Empty,
            Read<SocialSettings>(stored, SocialKey) ?? SocialSettings.Empty,
            Read<DeliverySettings>(stored, DeliveryKey) ?? DeliverySettings.Empty);
    }

    private static T? Read<T>(Dictionary<string, string> stored, string key)
        where T : class
    {
        if (!stored.TryGetValue(key, out var json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(json, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task SaveAsync<T>(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string key,
        T block,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            insert into tenant_settings (tenant_id, key, value)
            values (@tenantId, @key, @value::jsonb)
            on conflict (tenant_id, key) do update set value = excluded.value
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@key", key);
        command.Parameters.AddWithValue("@value", JsonSerializer.Serialize(block, Json));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task AuditAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid actorUserId,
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
        command.Parameters.AddWithValue("@action", AuditActions.StoreFaceUpdated);
        command.Parameters.AddWithValue("@targetType", AuditTargets.Store);
        command.Parameters.AddWithValue("@targetId", _session.TenantId);
        command.Parameters.AddWithValue("@details", "{\"blocks\":true}");
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
