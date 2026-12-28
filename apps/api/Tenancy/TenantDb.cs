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
/// On a read request there is no request transaction, so the work gets its own short
/// one, begun READ ONLY: a GET cannot write even by mistake. On a write request the
/// request already holds its connection and transaction, and the work runs on those -
/// opening a second connection there would mean two per request, and enough concurrent
/// authenticated writes would exhaust the pool with every request waiting for a
/// connection only it could release. The request's transaction is committed by
/// <see cref="TenantMiddleware"/>, after the response has been built.
///
/// <see cref="InTenantWriteAsync"/> is for bookkeeping only, never for business writes.
/// Bookkeeping is reachable from a GET, where no CSRF token is required, so anything
/// that changes what a user owns has to run in a request that is authenticated, CSRF
/// checked and committed as a unit: that is the write path, not this helper.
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
    /// Bookkeeping only (the session's last_seen_at), never a business write: on a read
    /// request this runs in its own short transaction, so it is reachable from a GET,
    /// where CSRF does not apply and nothing commits as a unit with anything else.
    /// </summary>
    public Task<T> InTenantWriteAsync<T>(
        Func<NpgsqlConnection, NpgsqlTransaction, CancellationToken, Task<T>> work,
        CancellationToken cancellationToken) =>
        RunAsync(readOnly: false, work, cancellationToken);

    /// <summary>
    /// Runs bookkeeping in a transaction of its own, never the request's. A touch that loses
    /// a race, times out, or hits any other error rolls back this transaction alone: the
    ///
    /// When the request already holds a transaction - which it does from TenantMiddleware
    /// onwards, before authentication even runs - this runs in a savepoint on that transaction
    /// rather than in a second one: a failure rolls back to the savepoint and the request's
    /// transaction stays usable, and it takes no second connection, so a small pool cannot
    /// turn bookkeeping into a request waiting for a connection only it could release. With no
    /// request transaction it opens its own, as it always did.
    /// request's transaction is still usable, so bookkeeping cannot fail the request.
    /// </summary>
    public Task<T> InTenantWriteOfItsOwnAsync<T>(
        Func<NpgsqlConnection, NpgsqlTransaction, CancellationToken, Task<T>> work,
        CancellationToken cancellationToken) =>
        RunAsync(readOnly: false, work, cancellationToken, ownTransaction: true);

    /// <summary>The savepoint bookkeeping runs in when the request already holds a transaction.</summary>
    private const string BookkeepingSavepoint = "bookkeeping";

    private async Task<T> RunAsync<T>(
        bool readOnly,
        Func<NpgsqlConnection, NpgsqlTransaction, CancellationToken, Task<T>> work,
        CancellationToken cancellationToken,
        bool ownTransaction = false)
    {
        if (!_session.IsResolved)
        {
            // Fail closed: without a tenant there is no context to set, and row level
            // security would return nothing at best.
            throw new InvalidOperationException(
                "No tenant is resolved for this request; TenantMiddleware did not run or rejected it.");
        }

        // A write request already holds its connection and transaction: use them.
        // Opening another connection here would take two per request, and enough
        // concurrent authenticated writes would exhaust the pool with every request
        // waiting for a connection only it could release.
        if (_session.Connection is { } requestConnection &&
            _session.Transaction is NpgsqlTransaction requestTransaction)
        {
            if (!ownTransaction)
            {
                return await work(requestConnection, requestTransaction, cancellationToken);
            }

            // Bookkeeping that must be able to fail alone, on the request's own transaction:
            // a savepoint. A failure here rolls back to the savepoint and leaves the request's
            // transaction usable, which is what the separate transaction was for - and it
            // takes no second connection. TenantMiddleware runs before authentication and has
            // already opened the request's connection, so an own transaction here would wait
            // for a connection only this request could release.
            requestTransaction.Save(BookkeepingSavepoint);
            try
            {
                var result = await work(requestConnection, requestTransaction, cancellationToken);
                requestTransaction.Release(BookkeepingSavepoint);
                return result;
            }
            catch
            {
                try
                {
                    requestTransaction.Rollback(BookkeepingSavepoint);
                }
                catch
                {
                    // The connection itself is gone: the request is already failing, and the
                    // savepoint cannot be rolled back on a dead connection.
                }

                throw;
            }
        }

        var connectionString = _configuration.GetConnectionString("App");
        if (string.IsNullOrEmpty(connectionString))
        {
            throw new InvalidOperationException("Connection string 'App' is not configured.");
        }

        try
        {
            return await RunInOwnTransactionAsync(connectionString, readOnly, work, cancellationToken);
        }
        catch (Exception exception) when (IsUnavailable(exception))
        {
            // The same empty 503 the write path answers when the database cannot be
            // reached: a read must not become a 500 with a stack trace in it.
            throw new TenantDatabaseUnavailableException("The tenant database is unreachable.", exception);
        }
    }

    /// <summary>
    /// True for a failure to reach or hold a connection; false for anything the server
    /// answered (a query error is not an outage) and for cancellation.
    /// </summary>
    private static bool IsUnavailable(Exception exception) => exception switch
    {
        PostgresException => false,
        NpgsqlException { IsTransient: true } => true,
        NpgsqlException { InnerException: System.Net.Sockets.SocketException or TimeoutException } => true,
        TimeoutException => true,
        _ => false,
    };

    private async Task<T> RunInOwnTransactionAsync<T>(
        string connectionString,
        bool readOnly,
        Func<NpgsqlConnection, NpgsqlTransaction, CancellationToken, Task<T>> work,
        CancellationToken cancellationToken)
    {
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
