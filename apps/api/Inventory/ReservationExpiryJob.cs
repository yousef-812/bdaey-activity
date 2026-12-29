using Npgsql;

namespace Bdaey.Api.Inventory;

/// <summary>
/// The reservation sweep: a hold whose expiry has passed is released, so the stock it was holding
/// is available to the next customer.
///
/// A reservation recorded expires_at and nothing honoured it, so a hold that ran out stayed
/// counted as reserved until somebody released or consumed it: a shelf could read unavailable for
/// a cart that had been abandoned hours before.
///
/// Only a hold is swept. A reservation that was consumed or released is left exactly as it is,
/// and the release is the one the API's own release endpoint makes: the status moves to released
/// and the reserved count comes down by the quantity, conditionally, so two sweeps running at once
/// cannot take the same hold off twice. Reserved is not on-hand, so no movement row is written -
/// the movement ledger explains what is on the shelf, and a hold never put anything on it.
///
/// The moment a hold expires it is over, so the boundary is <c>expires_at &lt;= now</c>. The order
/// expiry job uses <c>&lt; now</c> for the same idea; the difference is one instant and it is
/// recorded in docs/QUESTIONS.md rather than changed here.
///
/// It runs on the schema owner's connection, like the order expiry job: it is not a request,
/// nobody's host resolves a tenant for it, and it crosses tenants.
/// </summary>
public sealed class ReservationExpiryJob
{
    private readonly IConfiguration _configuration;
    private readonly TimeProvider _clock;

    public ReservationExpiryJob(IConfiguration configuration, TimeProvider clock)
    {
        _configuration = configuration;
        _clock = clock;
    }

    /// <summary>What one sweep did: how many holds it released, and how many it could not.</summary>
    public sealed record ReservationSweepOutcome(int Released, int Stuck);

    /// <summary>Every reservation it released, across every tenant.</summary>
    public async Task<ReservationSweepOutcome> RunAsync(CancellationToken cancellationToken)
    {
        var connectionString = _configuration.GetConnectionString("Migrations");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "The reservation sweep needs the schema owner's connection string; ConnectionStrings:Migrations is not set.");
        }

        var now = _clock.GetUtcNow().UtcDateTime;
        var released = new List<Guid>();
        var stuck = 0;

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

            var expired = new List<(Guid Id, Guid BranchId, Guid VariantId, int Quantity)>();
            await using (var select = connection.CreateCommand())
            {
                select.Transaction = transaction;
                select.CommandText = """
                    select id, branch_id, variant_id, quantity
                    from reservations
                    where tenant_id = @tenantId
                      and status = 'held'
                      and expires_at is not null
                      and expires_at <= @now
                    order by id
                    """;
                select.Parameters.AddWithValue("@tenantId", tenantId);
                select.Parameters.AddWithValue("@now", now);

                await using var reader = await select.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken))
                {
                    expired.Add((reader.GetGuid(0), reader.GetGuid(1), reader.GetGuid(2), reader.GetInt32(3)));
                }
            }

            foreach (var reservation in expired)
            {
                // The count comes down first, and the hold is only marked released when it did:
                // a hold marked released without the count moving would leave stock reserved for
                // a cart nobody is holding - the bug this job exists to fix, made permanent and
                // silent. A decrement that hits no row means the reserved count is already lower
                // than the hold, which is drift this sweep cannot explain, so the hold stays held
                // and is counted as stuck rather than pretended away.
                int taken;
                await using (var release = connection.CreateCommand())
                {
                    release.Transaction = transaction;
                    release.CommandText = """
                        update stock set reserved = reserved - @quantity, updated_at = now()
                        where tenant_id = @tenantId and branch_id = @branchId and variant_id = @variantId
                          and reserved >= @quantity
                        """;
                    release.Parameters.AddWithValue("@tenantId", tenantId);
                    release.Parameters.AddWithValue("@branchId", reservation.BranchId);
                    release.Parameters.AddWithValue("@variantId", reservation.VariantId);
                    release.Parameters.AddWithValue("@quantity", reservation.Quantity);
                    taken = await release.ExecuteNonQueryAsync(cancellationToken);
                }

                if (taken == 0)
                {
                    stuck++;
                    continue;
                }

                int marked;
                await using (var move = connection.CreateCommand())
                {
                    move.Transaction = transaction;
                    move.CommandText = """
                        update reservations set status = 'released'
                        where tenant_id = @tenantId and id = @id and status = 'held'
                        """;
                    move.Parameters.AddWithValue("@tenantId", tenantId);
                    move.Parameters.AddWithValue("@id", reservation.Id);
                    marked = await move.ExecuteNonQueryAsync(cancellationToken);
                }

                if (marked == 0)
                {
                    // The shop consumed or released it between the select and here. The count
                    // has already come down, so put it back: this hold is somebody else's story.
                    await using var restore = connection.CreateCommand();
                    restore.Transaction = transaction;
                    restore.CommandText = """
                        update stock set reserved = reserved + @quantity, updated_at = now()
                        where tenant_id = @tenantId and branch_id = @branchId and variant_id = @variantId
                        """;
                    restore.Parameters.AddWithValue("@tenantId", tenantId);
                    restore.Parameters.AddWithValue("@branchId", reservation.BranchId);
                    restore.Parameters.AddWithValue("@variantId", reservation.VariantId);
                    restore.Parameters.AddWithValue("@quantity", reservation.Quantity);
                    await restore.ExecuteNonQueryAsync(cancellationToken);

                    continue;
                }

                released.Add(reservation.Id);
            }

            await transaction.CommitAsync(cancellationToken);
        }

        return new ReservationSweepOutcome(released.Count, stuck);
    }
}
