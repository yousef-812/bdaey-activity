using Npgsql;

namespace Bdaey.Api.Platform;

/// <summary>
/// One unit of work against the platform tables, in the request's own transaction when
/// there is one and in a short transaction of its own otherwise.
///
/// The platform tables have no row level security: there is no tenant to scope them to,
/// and they are reachable only from the platform host with a platform session. What
/// protects them is the grant: bdaey_app has no privilege on any of them, and
/// bdaey_platform has exactly what the platform needs.
/// </summary>
public sealed class PlatformDb
{
    private readonly PlatformRequestSession? _session;
    private readonly IConfiguration _configuration;

    public PlatformDb(PlatformRequestSession? session, IConfiguration configuration)
    {
        _session = session;
        _configuration = configuration;
    }

    /// <summary>
    /// A store for a maintenance command: there is no request, so there is no session, and the
    /// connection comes from the Platform connection string. The operator's jobs use this; a
    /// request never does.
    /// </summary>
    public static PlatformDb ForMaintenance(IConfiguration configuration) => new(null, configuration);

    /// <summary>Runs the work in one READ ONLY transaction and commits it.</summary>
    public Task<T> ReadAsync<T>(
        Func<NpgsqlConnection, NpgsqlTransaction, CancellationToken, Task<T>> work,
        CancellationToken cancellationToken) =>
        RunAsync(readOnly: true, work, cancellationToken);

    /// <summary>
    /// A write: it runs in the request's own transaction when there is one, so it
    /// commits with the rest of the request, and in a short transaction of its own
    /// otherwise (the CLI, and the last_seen_at bookkeeping reachable from a GET).
    /// </summary>
    public Task<T> WriteAsync<T>(
        Func<NpgsqlConnection, NpgsqlTransaction, CancellationToken, Task<T>> work,
        CancellationToken cancellationToken) =>
        RunAsync(readOnly: false, work, cancellationToken);

    private async Task<T> RunAsync<T>(
        bool readOnly,
        Func<NpgsqlConnection, NpgsqlTransaction, CancellationToken, Task<T>> work,
        CancellationToken cancellationToken)
    {
        if (_session is not null && !_session.IsResolved)
        {
            throw new InvalidOperationException(
                "No platform request is resolved; PlatformMiddleware did not run or rejected the request.");
        }

        if (_session is
            {
                Connection: { } requestConnection,
                Transaction: NpgsqlTransaction requestTransaction,
            })
        {
            return await work(requestConnection, requestTransaction, cancellationToken);
        }

        var connectionString = _configuration.GetConnectionString("Platform");
        if (string.IsNullOrEmpty(connectionString))
        {
            throw new InvalidOperationException("Connection string 'Platform' is not configured.");
        }

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = (NpgsqlTransaction)await connection.BeginTransactionAsync(cancellationToken);

        if (readOnly)
        {
            await using var readOnlyCommand = connection.CreateCommand();
            readOnlyCommand.Transaction = transaction;
            readOnlyCommand.CommandText = "set transaction read only";
            await readOnlyCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        var result = await work(connection, transaction, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }
}
