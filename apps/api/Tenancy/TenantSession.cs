using System.Data.Common;
using Npgsql;

namespace Bdaey.Api.Tenancy;

/// <summary>
/// One connection and one transaction per request, owned by the request scope.
/// The connection runs as the app user; the transaction carries the tenant:
/// <c>select set_config('app.tenant_id', @id, true)</c> is local to it, so the
/// value disappears on COMMIT/ROLLBACK and can never leak to the next request
/// that reuses this pooled connection.
/// </summary>
public sealed class TenantSession : ITenantContext, IAsyncDisposable
{
    private NpgsqlConnection? _connection;
    private DbTransaction? _transaction;

    public Guid TenantId { get; private set; }

    public string Host { get; private set; } = string.Empty;

    public bool IsAttached => _connection is not null;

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

    internal async Task CommitAsync(CancellationToken cancellationToken)
    {
        if (_transaction is not null)
        {
            await _transaction.CommitAsync(cancellationToken);
            // Reset tenant_id so it doesn't leak through connection pool
            try
            {
                await using var resetCmd = _connection.CreateCommand();
                resetCmd.CommandText = "SELECT set_config('app.tenant_id', NULL, true)";
                await resetCmd.ExecuteNonQueryAsync();
            }
            catch { /* best-effort */ }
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
            // Reset the tenant_id setting so it cannot leak to the next request
            // through the connection pool. This is essential for test isolation.
            try
            {
                await using var resetCmd = _connection.CreateCommand();
                resetCmd.CommandText = "SELECT set_config('app.tenant_id', NULL, true)";
                await resetCmd.ExecuteNonQueryAsync();
            }
            catch { /* best-effort */ }
            await _transaction.DisposeAsync();
            _transaction = null;
        }

        if (_connection is not null)
        {
            // Best-effort reset before returning to pool
            try
            {
                await using var resetCmd = _connection.CreateCommand();
                resetCmd.CommandText = "SELECT set_config('app.tenant_id', NULL, true)";
                await resetCmd.ExecuteNonQueryAsync();
            }
            catch { /* best-effort */ }
            await _connection.DisposeAsync();
            _connection = null;
        }
    }
}
