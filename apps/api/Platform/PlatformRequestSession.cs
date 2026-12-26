using System.Data.Common;
using Npgsql;

namespace Bdaey.Api.Platform;

/// <summary>
/// What a platform request holds: the connection and transaction its writes commit in,
/// and the administrator it was authenticated as.
///
/// Same shape and same guarantee as <see cref="Tenancy.TenantSession"/>: a safe request
/// holds nothing and does its reads in short transactions of its own, and every other
/// request holds one connection and one transaction that commit before the client sees
/// the response. The difference is that there is no tenant here: the platform tables
/// belong to no tenant and carry no tenant id, which is exactly why bdaey_app has no
/// grant on them.
/// </summary>
public sealed class PlatformRequestSession : IAsyncDisposable
{
    private NpgsqlConnection? _connection;
    private DbTransaction? _transaction;

    /// <summary>The platform host this request arrived on. Empty until resolved.</summary>
    public string Host { get; private set; } = string.Empty;

    /// <summary>True once the middleware has accepted this as a platform request.</summary>
    public bool IsResolved { get; private set; }

    public bool HasTransaction => _transaction is not null;

    /// <summary>
    /// Explicit opt-in to commit a 4xx that still wrote something which must survive:
    /// the failed-login counter behind a 401 is the only case, exactly as on the tenant
    /// side.
    /// </summary>
    public bool CommitOnClientError { get; set; }

    internal NpgsqlConnection? Connection => _connection;

    internal DbTransaction? Transaction => _transaction;

    /// <summary>The read path: nothing held.</summary>
    internal void Resolve(string host)
    {
        if (IsResolved)
        {
            throw new InvalidOperationException("The platform request session is already resolved.");
        }

        Host = host;
        IsResolved = true;
    }

    /// <summary>The write path: the request's own connection and transaction.</summary>
    internal void Attach(NpgsqlConnection connection, DbTransaction transaction, string host)
    {
        if (IsResolved)
        {
            throw new InvalidOperationException("The platform request session is already resolved.");
        }

        _connection = connection;
        _transaction = transaction;
        Host = host;
        IsResolved = true;
    }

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
