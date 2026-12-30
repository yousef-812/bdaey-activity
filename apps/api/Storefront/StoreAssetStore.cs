using System.Text.Json;
using Bdaey.Api.Catalog;
using Bdaey.Api.Identity;
using Bdaey.Api.Tenancy;
using Npgsql;

namespace Bdaey.Api.Storefront;

/// <summary>One uploaded face picture: its key, the URL the browser loads, and what it is.</summary>
public sealed record StoreAssetRecord(
    Guid Id,
    string ImageKey,
    string ImageUrl,
    long Bytes,
    int Width,
    int Height);

/// <summary>
/// The shop's own pictures: the hero image and the editorial one. They are bytes in the object
/// store with no product row behind them, so the dashboard can upload a picture before anything
/// points at it. What the picture is decided by its bytes, exactly as a product image is.
/// </summary>
public sealed class StoreAssetStore
{
    private readonly TenantSession _session;
    private readonly TenantDb _db;
    private readonly IObjectStorage _storage;

    public StoreAssetStore(TenantSession session, TenantDb db, IObjectStorage storage)
    {
        _session = session;
        _db = db;
        _storage = storage;
    }

    public Task<CatalogWriteResult<StoreAssetRecord>> AddAsync(
        byte[] content,
        Guid actorUserId,
        CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                if (content.Length == 0)
                {
                    return CatalogWriteResult<StoreAssetRecord>.Rejected("the file is empty");
                }

                if (content.Length > CatalogRules.MaxImageBytes)
                {
                    return CatalogWriteResult<StoreAssetRecord>.Rejected(
                        $"an image must be at most {CatalogRules.MaxImageBytes / (1024 * 1024)} MB");
                }

                var detected = ImageInspector.Detect(content);
                if (detected is null)
                {
                    return CatalogWriteResult<StoreAssetRecord>.Rejected(
                        "only JPEG, PNG and WebP images are accepted");
                }

                var assetId = Guid.NewGuid();
                var key = StoreAssetKey.Create(_session.TenantId, assetId, detected.Extension);

                await _storage.PutAsync(key, content, detected.ContentType, ct);

                await AuditAsync(connection, transaction, actorUserId, assetId, content.LongLength,
                    detected.Width, detected.Height, ct);

                return CatalogWriteResult<StoreAssetRecord>.Ok(new StoreAssetRecord(
                    assetId, key, ImageUrl.For(key), content.LongLength, detected.Width, detected.Height));
            },
            cancellationToken);

    private async Task AuditAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid actorUserId,
        Guid assetId,
        long bytes,
        int width,
        int height,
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
        command.Parameters.AddWithValue("@action", AuditActions.StoreAssetUploaded);
        command.Parameters.AddWithValue("@targetType", AuditTargets.Store);
        command.Parameters.AddWithValue("@targetId", assetId);
        command.Parameters.AddWithValue("@details", JsonSerializer.Serialize(new { bytes, width, height }));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
