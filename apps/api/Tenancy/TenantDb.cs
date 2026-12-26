using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Bdaey.Api.Tenancy;

/// <summary>
/// Runs one unit of work in its own short transaction, scoped to the request's tenant,
/// and finishes that transaction before the caller serializes anything. This is what
/// keeps a read request from holding a connection and a transaction for its whole
/// duration: the read is one transaction that commits at once, and the response is
/// then written with nothing open.
///
/// Read work runs in a READ ONLY transaction, so a GET cannot write even by mistake.
/// Writes on a request that is not a safe method belong to the request's own
/// transaction (see <see cref="TenantSession"/>) and are committed by
/// <see cref="TenantMiddleware"/> after the response has been built;
/// <see cref="InTenantWriteAsync"/> exists only for bookkeeping that must not join or
/// extend that transaction.
/// </summary>
public sealed class TenantDb
{
    private readonly TenantSession _session;
    private readonly IConfiguration _configuration;

    public TenantDb(TenantSession session, IConfiguration configuration)
    {
        _session = session;
        _configuration = configuration;
    }

    /// <summary>Runs the work in one READ ONLY transaction and commits it.</summary>
    public Task<T> InTenantAsync<T>(
        Func<NpgsqlConnection, NpgsqlTransaction, CancellationToken, Task<T>> work,
        CancellationToken cancellationToken) =>
        RunAsync(readOnly: true, work, cancellationToken);

    /// <summary>The same, with an Entity Framework context bound to that transaction.</summary>
    public Task<T> InTenantAsync<T>(
        Func<AppDbContext, CancellationToken, Task<T>> work,
        CancellationToken cancellationToken) =>
        RunAsync(
            readOnly: true,
            async (connection, transaction, ct) =>
            {
                var options = new DbContextOptionsBuilder<AppDbContext>()
                    .UseNpgsql(connection)
                    .Options;

                await using var context = new AppDbContext(options);
                context.Database.UseTransaction(transaction);
                return await work(context, ct);
            },
            cancellationToken);

    /// <summary>
    /// A short read-write transaction of its own: for bookkeeping that must neither
    /// join the request's transaction nor extend it.
    /// </summary>
    public Task<T> InTenantWriteAsync<T>(
        Func<NpgsqlConnection, NpgsqlTransaction, CancellationToken, Task<T>> work,
        CancellationToken cancellationToken) =>
        RunAsync(readOnly: false, work, cancellationToken);

    private async Task<T> RunAsync<T>(
        bool readOnly,
        Func<NpgsqlConnection, NpgsqlTransaction, CancellationToken, Task<T>> work,
        CancellationToken cancellationToken)
    {
        if (!_session.IsResolved)
        {
            // Fail closed: without a tenant there is no context to set, and row level
            // security would return nothing at best.
            throw new InvalidOperationException(
                "No tenant is resolved for this request; TenantMiddleware did not run or rejected it.");
        }

        var connectionString = _configuration.GetConnectionString("App");
        if (string.IsNullOrEmpty(connectionString))
        {
            throw new InvalidOperationException("Connection string 'App' is not configured.");
        }

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = (NpgsqlTransaction)await connection.BeginTransactionAsync(cancellationToken);

        if (readOnly)
        {
            // First statement in the transaction, so it governs the whole of it: a read
            // path that tries to write fails with 25006 instead of succeeding quietly.
            await using var readOnlyCommand = connection.CreateCommand();
            readOnlyCommand.Transaction = transaction;
            readOnlyCommand.CommandText = "set transaction read only";
            await readOnlyCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        // Transaction-local, exactly as TenantMiddleware does it for the write path:
        // it dies with COMMIT and cannot leak through the pool.
        await using (var scope = connection.CreateCommand())
        {
            scope.Transaction = transaction;
            scope.CommandText = "select set_config('app.tenant_id', @tenantId, true)";
            scope.Parameters.AddWithValue("@tenantId", _session.TenantId.ToString());
            await scope.ExecuteNonQueryAsync(cancellationToken);
        }

        var result = await work(connection, transaction, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }
}
