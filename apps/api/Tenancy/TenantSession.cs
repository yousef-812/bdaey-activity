using System.Data.Common;
using Npgsql;

namespace Bdaey.Api.Tenancy;

/// <summary>
/// One connection and one transaction per request, owned by the request scope.
/// The connection runs as the app user; the transaction carries the tenant:
/// <c>select set_config('app.tenant_id', @id, true)</c> is local to it, so the
/// value disappears on COMMIT/ROLLBACK and can never leak to the next request
/// that reuses this pooled connection. That is the whole reset: there is nothing
/// to clear afterwards, on this connection or any other.
/// </summary>
public sealed class TenantSession : ITenantContext, IAsyncDisposable
{
    private NpgsqlConnection? _connection;
    private DbTransaction? _transaction;

    public Guid TenantId { get; private set; }

    public string Host { get; private set; } = string.Empty;

    public bool IsAttached => _connection is not null;

    /// <summary>
    /// Explicit opt-in to commit a response the pipeline would otherwise roll back:
    /// a 4xx that still wrote something which has to survive. The failed-login
    /// counter behind a 401 is the only case today, and login sets it for that
    /// write alone; every other 4xx keeps rolling back.
    /// </summary>
    public bool CommitOnClientError { get; set; }

    internal NpgsqlConnection? Connection => _connection;

    internal DbTransaction? Transaction => _transaction;

    internal void Attach(NpgsqlConnection connection, DbTransaction transaction, Guid tenantId, string host)
    {
        if (_connection is not null)
        {
            throw new InvalidOperationException("Tenant session is already attached.");
        }

        _connection = connection;
        _transaction = transaction;
        TenantId = tenantId;
        Host = host;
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
