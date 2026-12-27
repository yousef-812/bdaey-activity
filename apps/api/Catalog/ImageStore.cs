using Bdaey.Api.Identity;
using Bdaey.Api.Tenancy;
using Npgsql;

namespace Bdaey.Api.Catalog;

/// <summary>
/// Product images: the row, and the bytes behind it.
///
/// The bytes are written through <see cref="IObjectStorage"/> under a key the server
/// generates from the tenant, the product and the image id, so no client string ever
/// becomes a path. The format is decided from the bytes themselves, and the size from the
/// configured limit, before anything is stored.
///
/// The row and the object are ordered so a failure leaves nothing behind: the row is
/// inserted first and the object written after it, both inside the request's transaction.
/// If the write throws, the transaction rolls back and the row never existed; if the
/// commit itself fails after the write, the object is orphaned rather than the row being
/// dangling, which is the harmless direction (docs/QUESTIONS.md).
/// </summary>
public sealed class ImageStore
{
    private readonly TenantSession _session;
    private readonly TenantDb _db;
    private readonly IObjectStorage _storage;

    public ImageStore(TenantSession session, TenantDb db, IObjectStorage storage)
    {
        _session = session;
        _db = db;
        _storage = storage;
    }

    public Task<CatalogWriteResult<ImageRecord>> AddAsync(
        Guid productId,
        byte[] content,
        Guid actorUserId,
        CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                if (content.Length == 0)
                {
                    return CatalogWriteResult<ImageRecord>.Rejected("the file is empty");
                }

                if (content.Length > CatalogRules.MaxImageBytes)
                {
                    return CatalogWriteResult<ImageRecord>.Rejected(
                        $"an image must be at most {CatalogRules.MaxImageBytes / (1024 * 1024)} MB");
                }

                var detected = ImageInspector.Detect(content);
                if (detected is null)
                {
                    return CatalogWriteResult<ImageRecord>.Rejected("only JPEG, PNG and WebP images are accepted");
                }

                await using (var product = connection.CreateCommand())
                {
                    product.Transaction = transaction;
                    product.CommandText = """
                        select 1 from products where tenant_id = @tenantId and id = @id for update
                        """;
                    product.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    product.Parameters.AddWithValue("@id", productId);
                    if (await product.ExecuteScalarAsync(ct) is null)
                    {
                        return CatalogWriteResult<ImageRecord>.NotFound("no such product");
                    }
                }

                await using (var count = connection.CreateCommand())
                {
                    count.Transaction = transaction;
                    count.CommandText = """
                        select count(*) from product_images where tenant_id = @tenantId and product_id = @productId
                        """;
                    count.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    count.Parameters.AddWithValue("@productId", productId);
                    if ((long)(await count.ExecuteScalarAsync(ct))! >= CatalogRules.MaxImagesPerProduct)
                    {
                        return CatalogWriteResult<ImageRecord>.Rejected(
                            $"a product has at most {CatalogRules.MaxImagesPerProduct} images");
                    }
                }

                var imageId = Guid.NewGuid();
                var key = ImageKey.Create(_session.TenantId, productId, imageId, detected.Extension);
                var sort = await NextSortAsync(connection, transaction, productId, ct);

                await using (var insert = connection.CreateCommand())
                {
                    insert.Transaction = transaction;
                    insert.CommandText = """
                        insert into product_images (tenant_id, id, product_id, object_key, sort, bytes, width, height)
                        values (@tenantId, @id, @productId, @objectKey, @sort, @bytes, @width, @height)
                        """;
                    insert.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    insert.Parameters.AddWithValue("@id", imageId);
                    insert.Parameters.AddWithValue("@productId", productId);
                    insert.Parameters.AddWithValue("@objectKey", key);
                    insert.Parameters.AddWithValue("@sort", sort);
                    insert.Parameters.AddWithValue("@bytes", content.LongLength);
                    insert.Parameters.AddWithValue("@width", detected.Width);
                    insert.Parameters.AddWithValue("@height", detected.Height);
                    await insert.ExecuteNonQueryAsync(ct);
                }

                // The bytes are the billed thing: bytes is recorded on the row above, and
                // the product's version moves so a stale editor sees the change.
                await _storage.PutAsync(key, content, detected.ContentType, ct);

                await using (var bump = connection.CreateCommand())
                {
                    bump.Transaction = transaction;
                    bump.CommandText = """
                        update products set version = version + 1, updated_at = now()
                        where tenant_id = @tenantId and id = @id
                        """;
                    bump.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    bump.Parameters.AddWithValue("@id", productId);
                    await bump.ExecuteNonQueryAsync(ct);
                }

                await AuditAsync(connection, transaction, actorUserId, AuditActions.ImageAdded, productId,
                    new { imageId, bytes = content.LongLength, width = detected.Width, height = detected.Height }, ct);

                return CatalogWriteResult<ImageRecord>.Ok(new ImageRecord(
                    imageId, key, ImageUrl.For(key), sort, content.LongLength, detected.Width, detected.Height));
            },
            cancellationToken);

    public async Task<CatalogWriteResult<Guid>> RemoveAsync(
        Guid productId,
        Guid imageId,
        Guid actorUserId,
        CancellationToken cancellationToken)
    {
        string? removedKey = null;

        var result = await _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                string? key = null;
                await using (var select = connection.CreateCommand())
                {
                    select.Transaction = transaction;
                    select.CommandText = """
                        select object_key from product_images
                        where tenant_id = @tenantId and product_id = @productId and id = @id
                        for update
                        """;
                    select.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    select.Parameters.AddWithValue("@productId", productId);
                    select.Parameters.AddWithValue("@id", imageId);
                    key = await select.ExecuteScalarAsync(ct) as string;
                }

                if (key is null)
                {
                    return CatalogWriteResult<Guid>.NotFound("no such image");
                }

                await using (var delete = connection.CreateCommand())
                {
                    delete.Transaction = transaction;
                    delete.CommandText = """
                        delete from product_images
                        where tenant_id = @tenantId and product_id = @productId and id = @id
                        """;
                    delete.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    delete.Parameters.AddWithValue("@productId", productId);
                    delete.Parameters.AddWithValue("@id", imageId);
                    await delete.ExecuteNonQueryAsync(ct);
                }

                await using (var bump = connection.CreateCommand())
                {
                    bump.Transaction = transaction;
                    bump.CommandText = """
                        update products set version = version + 1, updated_at = now()
                        where tenant_id = @tenantId and id = @id
                        """;
                    bump.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    bump.Parameters.AddWithValue("@id", productId);
                    await bump.ExecuteNonQueryAsync(ct);
                }

                await AuditAsync(connection, transaction, actorUserId, AuditActions.ImageRemoved, productId,
                    new { imageId }, ct);

                removedKey = key;
                return CatalogWriteResult<Guid>.Ok(imageId);
            },
            cancellationToken);

        if (removedKey is not null)
        {
            // The bytes go only once the row is really gone. Deleting first is what leaves a row
            // pointing at a file that does not exist when the commit then fails; an object left
            // behind by a failed delete is the harmless half of that trade.
            _session.AfterCommit(() => _storage.DeleteAsync(removedKey, CancellationToken.None));
        }

        return result;
    }

    private async Task<int> NextSortAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid productId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            select coalesce(max(sort) + 1, 0) from product_images
            where tenant_id = @tenantId and product_id = @productId
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@productId", productId);
        return (int)(await command.ExecuteScalarAsync(cancellationToken))!;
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
}
