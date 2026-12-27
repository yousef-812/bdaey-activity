using System.Text.Json;
using Bdaey.Api.Identity;
using Bdaey.Api.Inventory;
using Npgsql;

namespace Bdaey.Api.Storefront;

/// <summary>
/// Cancels unpaid transfer orders once their hold has run out, and gives the stock back.
///
/// It runs on the owner connection and walks the tenants one at a time, setting the tenant
/// context for each, because it is the one order job that is not a request: nobody's host
/// resolves a tenant for it. Cancelling is a conditional update from pending or confirmed, so
/// a run that overlaps another - or a shop that cancels the same order at the same moment -
/// still cancels it once, and the release follows from the state that actually moved.
/// </summary>
public sealed class OrderExpiryJob
{
    private readonly IConfiguration _configuration;

    public OrderExpiryJob(IConfiguration configuration) => _configuration = configuration;

    /// <summary>Every order it cancelled, across every tenant.</summary>
    public async Task<List<Guid>> RunAsync(CancellationToken cancellationToken)
    {
        var connectionString = _configuration.GetConnectionString("Migrations");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "The expiry job needs the schema owner's connection string; ConnectionStrings:Migrations is not set.");
        }

        var cancelled = new List<Guid>();
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);

        var tenants = new List<Guid>();
        await using (var list = connection.CreateCommand())
        {
            list.CommandText = "select id from tenants order by id";
            await using var reader = await list.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                tenants.Add(reader.GetGuid(0));
            }
        }

        foreach (var tenantId in tenants)
        {
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

            await using (var context = connection.CreateCommand())
            {
                context.Transaction = transaction;
                context.CommandText = "select set_config('app.tenant_id', @tenantId, true)";
                context.Parameters.AddWithValue("@tenantId", tenantId.ToString());
                await context.ExecuteNonQueryAsync(cancellationToken);
            }

            var expired = new List<Guid>();
            await using (var select = connection.CreateCommand())
            {
                select.Transaction = transaction;
                select.CommandText = """
                    select id from orders
                    where tenant_id = @tenantId
                      and status in ('pending', 'confirmed')
                      and payment_method = 'transfer'
                      and payment_status = 'unpaid'
                      and expires_at is not null and expires_at < now()
                    order by id
                    """;
                select.Parameters.AddWithValue("@tenantId", tenantId);

                await using var reader = await select.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken))
                {
                    expired.Add(reader.GetGuid(0));
                }
            }

            foreach (var orderId in expired)
            {
                await using (var cancel = connection.CreateCommand())
                {
                    cancel.Transaction = transaction;
                    cancel.CommandText = """
                        update orders set status = 'cancelled', updated_at = now()
                        where tenant_id = @tenantId and id = @id
                          and status in ('pending', 'confirmed')
                          and payment_status = 'unpaid'
                          and expires_at is not null and expires_at < now()
                        """;
                    cancel.Parameters.AddWithValue("@tenantId", tenantId);
                    cancel.Parameters.AddWithValue("@id", orderId);
                    if (await cancel.ExecuteNonQueryAsync(cancellationToken) == 0)
                    {
                        continue;
                    }
                }

                await InventoryService.ReleaseHoldsCoreAsync(
                    connection, transaction, tenantId, "order", orderId, cancellationToken);

                await using (var history = connection.CreateCommand())
                {
                    history.Transaction = transaction;
                    history.CommandText = """
                        insert into order_events (tenant_id, order_id, kind, note)
                        values (@tenantId, @orderId, 'cancelled', 'expired')
                        """;
                    history.Parameters.AddWithValue("@tenantId", tenantId);
                    history.Parameters.AddWithValue("@orderId", orderId);
                    await history.ExecuteNonQueryAsync(cancellationToken);
                }

                await using (var audit = connection.CreateCommand())
                {
                    audit.Transaction = transaction;
                    audit.CommandText = """
                        insert into audit_logs (tenant_id, actor_user_id, action, target_type, target_id, details)
                        values (@tenantId, null, 'order.expired', 'order', @orderId, @details::jsonb)
                        """;
                    audit.Parameters.AddWithValue("@tenantId", tenantId);
                    audit.Parameters.AddWithValue("@orderId", orderId);
                    audit.Parameters.AddWithValue("@details", JsonSerializer.Serialize(new { reason = "expired" }));
                    await audit.ExecuteNonQueryAsync(cancellationToken);
                }

                cancelled.Add(orderId);
            }

            await transaction.CommitAsync(cancellationToken);
        }

        return cancelled;
    }
}
