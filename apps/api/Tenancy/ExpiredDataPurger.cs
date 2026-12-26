using Npgsql;

namespace Bdaey.Api.Tenancy;

/// <summary>
/// The daily cleanup: expired sessions and expired or used password reset tokens, for
/// every tenant.
///
/// It runs as the schema owner, not as the application's role, because the app is
/// deliberately not allowed to DELETE a reset token (it may only stamp used_at, so the
/// trail of what was issued stays readable). That also means it sets the tenant context
/// inside each tenant's own transaction: sessions and password_reset_tokens are under
/// FORCE row level security, and the owner is not exempt from it either.
///
/// With no migrations connection configured it does nothing and says so at error level.
/// A purge that silently stopped running would grow the tables without limit, and a
/// missing credential is a deployment mistake, not a normal state.
/// </summary>
public sealed class ExpiredDataPurger : BackgroundService
{
    /// <summary>Used tokens are kept for a day, so a support question can still be answered.</summary>
    private static readonly TimeSpan UsedTokenRetention = TimeSpan.FromDays(1);

    public static readonly TimeSpan Interval = TimeSpan.FromHours(24);

    private readonly IConfiguration _configuration;
    private readonly ILogger<ExpiredDataPurger> _logger;

    public ExpiredDataPurger(IConfiguration configuration, ILogger<ExpiredDataPurger> logger)
    {
        _configuration = configuration;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        try
        {
            // The first run is one interval away: expired rows can wait a day, and a
            // restart loop must not turn into a purge loop.
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    await PurgeAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    // A failed purge is logged and retried tomorrow; it must never take
                    // the application down.
                    _logger.LogError(exception, "The expired data purge failed.");
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Shutting down.
        }
    }

    /// <summary>
    /// Removes expired sessions and expired or used reset tokens in every tenant, and
    /// returns how many rows it removed. Public so a test can run it without waiting a
    /// day.
    /// </summary>
    public async Task<int> PurgeAsync(CancellationToken cancellationToken)
    {
        var connectionString = _configuration.GetConnectionString("Migrations");
        if (string.IsNullOrEmpty(connectionString))
        {
            _logger.LogError(
                "The expired data purge did not run: ConnectionStrings:Migrations is not configured. " +
                "Expired sessions and reset tokens will accumulate.");
            return 0;
        }

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);

        var tenantIds = new List<Guid>();
        await using (var tenants = connection.CreateCommand())
        {
            tenants.CommandText = "select id from tenants";
            await using var reader = await tenants.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                tenantIds.Add(reader.GetGuid(0));
            }
        }

        var removed = 0;
        foreach (var tenantId in tenantIds)
        {
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

            await using (var scope = connection.CreateCommand())
            {
                scope.Transaction = transaction;
                scope.CommandText = "select set_config('app.tenant_id', @tenantId, true)";
                scope.Parameters.AddWithValue("@tenantId", tenantId.ToString());
                await scope.ExecuteNonQueryAsync(cancellationToken);
            }

            await using (var sessions = connection.CreateCommand())
            {
                sessions.Transaction = transaction;
                sessions.CommandText = "delete from sessions where tenant_id = @tenantId and expires_at <= now()";
                sessions.Parameters.AddWithValue("@tenantId", tenantId);
                removed += await sessions.ExecuteNonQueryAsync(cancellationToken);
            }

            await using (var tokens = connection.CreateCommand())
            {
                tokens.Transaction = transaction;
                tokens.CommandText = """
                    delete from password_reset_tokens
                    where tenant_id = @tenantId
                      and (expires_at <= now() or used_at <= now() - @retention)
                    """;
                tokens.Parameters.AddWithValue("@tenantId", tenantId);
                tokens.Parameters.AddWithValue("@retention", UsedTokenRetention);
                removed += await tokens.ExecuteNonQueryAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
        }

        _logger.LogInformation(
            "Purged {Removed} expired rows across {Tenants} tenants.", removed, tenantIds.Count);

        return removed;
    }
}
