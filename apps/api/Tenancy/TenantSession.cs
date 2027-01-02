using System.Data.Common;
using Npgsql;

namespace Bdaey.Api.Tenancy;

/// <summary>
/// What the request knows about its tenant, owned by the request scope.
///
/// A safe request (GET, HEAD, OPTIONS) is only resolved: the tenant id and host are
/// known and nothing is held. Its reads each run in a short transaction of their own
/// (<see cref="TenantDb"/>) that finishes before the response is serialized.
///
/// Every other request is attached: one connection and one transaction for the whole
/// request, so its writes commit as a unit and before the client sees the response.
/// The connection runs as the app user and the transaction carries the tenant:
/// <c>select set_config('app.tenant_id', @id, true)</c> is local to it, so the value
/// disappears on COMMIT/ROLLBACK and can never leak to the next request that reuses
/// this pooled connection. That is the whole reset: there is nothing to clear
/// afterwards, on this connection or any other.
/// </summary>
public sealed class TenantSession : ITenantContext, IAsyncDisposable
{
    private NpgsqlConnection? _connection;
    private DbTransaction? _transaction;

    public Guid TenantId { get; private set; }

    public string Host { get; private set; } = string.Empty;

    /// <summary>
    /// Every host name this tenant answers on, lower-cased, from the `domains` table.
    ///
    /// It is the allowlist <see cref="Identity.RequestOrigin"/> checks a browser's Origin
    /// against. The Host header cannot do that job when a front end on another host proxies
    /// the request here: Host is then the API's own address, and the Origin is the only
    /// statement of which host the browser was actually talking to.
    /// </summary>
    public IReadOnlyList<string> Domains { get; private set; } = [];

    /// <summary>
    /// The tenant is known. True for a read request too, which has no transaction: use
    /// <see cref="HasTransaction"/> to ask about the write path.
    /// </summary>
    public bool IsResolved { get; private set; }

    /// <summary>The request's own write transaction is attached.</summary>
    public bool HasTransaction => _transaction is not null;
    private readonly List<Func<Task>> _afterCommit = [];

    /// <summary>
    /// Work that must not run until this request's transaction has committed: deleting an
    /// object whose row is being removed is the case. On a rollback nothing here runs, and the
    /// work is dropped with the scope.
    /// </summary>
    public void AfterCommit(Func<Task> work) => _afterCommit.Add(work);

    internal async Task RunAfterCommitAsync()
    {
        var pending = _afterCommit.ToList();
        _afterCommit.Clear();

        foreach (var work in pending)
        {
            await work();
        }
    }


    /// <summary>
    /// Explicit opt-in to commit a response the pipeline would otherwise roll back:
    /// a 4xx that still wrote something which has to survive. The failed-login
    /// counter behind a 401 is the only case today, and login sets it for that
    /// write alone; every other 4xx keeps rolling back.
    /// </summary>
    public bool CommitOnClientError { get; set; }

    internal NpgsqlConnection? Connection => _connection;

    internal DbTransaction? Transaction => _transaction;

    /// <summary>
    /// The read path: the tenant, and nothing else. No connection is kept, so a read
    /// request cannot hold a pooled connection while it works.
    /// </summary>
    internal void Resolve(Guid tenantId, string host, IReadOnlyList<string> domains)
    {
        if (IsResolved)
        {
            throw new InvalidOperationException("Tenant session is already resolved.");
        }

        TenantId = tenantId;
        Host = host;
        Domains = domains;
        IsResolved = true;
    }

    /// <summary>The write path: the tenant and the request's own transaction.</summary>
    internal void Attach(
        NpgsqlConnection connection,
        DbTransaction transaction,
        Guid tenantId,
        string host,
        IReadOnlyList<string> domains)
    {
        if (IsResolved)
        {
            throw new InvalidOperationException("Tenant session is already resolved.");
        }

        _connection = connection;
        _transaction = transaction;
        TenantId = tenantId;
        Host = host;
        Domains = domains;
        IsResolved = true;
    }

    /// <summary>
    /// Commits the request's transaction. The caller supplies its own bounded
    /// token: the commit is the point of no return, so it must not be cancelled
    /// by the client and must not wait forever on a stuck database.
    /// </summary>
    internal async Task CommitAsync(CancellationToken cancellationToken)
    {
        if (_transaction is not null)
        {
            await _transaction.CommitAsync(cancellationToken);
        }
    }

    internal async Task RollbackAsync()
    {
        if (_transaction is not null)
        {
            try
            {
                await _transaction.RollbackAsync();
            }
            catch
            {
                // The connection may already be broken; disposing rolls back anyway.
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_transaction is not null)
        {
            // Disposing rolls back anything that was not committed, which also ends
            // the transaction that held the tenant setting.
            await _transaction.DisposeAsync();
            _transaction = null;
        }

        if (_connection is not null)
        {
            await _connection.DisposeAsync();
            _connection = null;
        }
    }
}
