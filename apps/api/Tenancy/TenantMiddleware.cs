using Npgsql;

namespace Bdaey.Api.Tenancy;

/// <summary>
/// Resolves the tenant from the Host header and scopes the whole request to it.
///
/// Rules (CLAUDE.md "Tenant isolation", 1-3 and 6):
/// - Exact host match against the `domains` table: lower-cased, port removed,
///   no wildcards, no default tenant and no fallback.
/// - An unknown domain (host looked up, no row) is the only 404. Every other
///   failure (missing host/config, database error) is a 503 and is logged
///   server-side; the client never receives internal details. No default
///   tenant, no fallback database.
/// - The tenant id is set once, per transaction:
///   `select set_config('app.tenant_id', @id, true)` — local to the request's
///   transaction, so it dies with COMMIT/ROLLBACK and cannot leak through the
///   connection pool to the next request.  We explicitly reset the session‑level
///   setting after commit so that pooled connections do not carry over the old value.
/// - The response is buffered until the transaction has committed, so the client
///   never receives a 2xx for work that was not stored: a failed commit discards
///   the buffered response and answers 503 with no internal detail.
/// </summary>
public sealed class TenantMiddleware
{
    /// <summary>
    /// Platform-level endpoints that run without a tenant. Anonymous endpoints
    /// are listed here explicitly and reviewed; everything else requires a tenant.
    /// </summary>
    private static readonly string[] AnonymousPaths = ["/", "/health"];

    /// <summary>
    /// Upper bound for the commit itself. The commit is the point of no return,
    /// so it must not wait forever on a stuck database, and it must not be
    /// cancellable by the client.
    /// </summary>
    private static readonly TimeSpan CommitTimeout = TimeSpan.FromSeconds(30);

    private readonly RequestDelegate _next;
    private readonly IConfiguration _configuration;
    private readonly ILogger<TenantMiddleware> _logger;

    public TenantMiddleware(
        RequestDelegate next,
        IConfiguration configuration,
        ILogger<TenantMiddleware> logger)
    {
        _next = next;
        _configuration = configuration;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context, TenantSession session)
    {
        if (IsAnonymous(context.Request.Path))
        {
            await _next(context);
            return;
        }

        // HostString.Host drops the port and keeps the case; normalise both.
        var host = context.Request.Host.Host.ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(host))
        {
            // Not an "unknown domain" — the request itself is unusable. 503.
            await RejectAsync(
                context, StatusCodes.Status503ServiceUnavailable,
                "The request has no Host header.");
            return;
        }

        var appConnectionString = _configuration.GetConnectionString("App");
        if (string.IsNullOrEmpty(appConnectionString))
        {
            // Server misconfiguration, not an unknown domain. 503.
            await RejectAsync(
                context, StatusCodes.Status503ServiceUnavailable,
                "Connection string 'App' is not configured.");
            return;
        }

        NpgsqlConnection? connection = null;
        Guid tenantId;
        try
        {
            connection = new NpgsqlConnection(appConnectionString);
            await connection.OpenAsync(context.RequestAborted);

            tenantId = await ResolveTenantAsync(connection, host, context.RequestAborted);
        }
        catch (TenantNotFoundException)
        {
            // The only 404: the domain was looked up and has no tenant.
            if (connection is not null)
            {
                await connection.DisposeAsync();
            }

            await RejectAsync(
                context, StatusCodes.Status404NotFound,
                $"No tenant is registered for host '{host}'.");
            return;
        }
        catch (Exception exception)
        {
            // Any other failure (connect, query, ...) is a server-side problem:
            // 503, logged with details, nothing leaked to the client.
            if (connection is not null)
            {
                await connection.DisposeAsync();
            }

            await RejectAsync(
                context, StatusCodes.Status503ServiceUnavailable,
                $"Tenant resolution failed for host '{host}'.", exception);
            return;
        }

        var transaction = await connection.BeginTransactionAsync(context.RequestAborted);
        try
        {
            await using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                // Use @tenantId instead of $1 for proper Npgsql parameter binding
                command.CommandText = "select set_config('app.tenant_id', @tenantId, true)";
                // set_config expects text parameters; passing Guid directly causes
                // "function set_config(unknown, uuid, boolean) does not exist" error.
                command.Parameters.AddWithValue("@tenantId", tenantId.ToString());
                await command.ExecuteNonQueryAsync(context.RequestAborted);
            }
        }
        catch (Exception exception)
        {
            await transaction.DisposeAsync();
            await connection.DisposeAsync();
            await RejectAsync(
                context, StatusCodes.Status503ServiceUnavailable,
                $"Could not set the tenant context for host '{host}'.", exception);
            return;
        }

        // The session takes ownership of connection + transaction; the request
        // scope disposes them after the response, returning them to the pool.
        session.Attach(connection, transaction, tenantId, host);

        // From here the response body is buffered: the pipeline writes into memory,
        // the transaction commits, and only then does anything reach the client.
        // That ordering is the contract — a 2xx must never describe work that was
        // not stored.
        var originalBody = context.Response.Body;
        var bufferedBody = new MemoryStream();
        context.Response.Body = bufferedBody;

        try
        {
            try
            {
                await _next(context);
            }
            catch
            {
                await session.RollbackAsync();
                throw;
            }

            // The commit runs on its own bounded token: a client disconnect must
            // not cancel a transaction whose outcome is already decided, and a
            // cancelled commit must not be mistaken for a successful one.
            using var commitTimeout = new CancellationTokenSource(CommitTimeout);
            try
            {
                await session.CommitAsync(commitTimeout.Token);
            }
            catch (Exception exception)
            {
                // Nothing was stored, so nothing may be sent: drop the buffered
                // response and answer 503 without any internal detail.
                await session.RollbackAsync();
                RejectCommitFailure(context, host, exception);
                return;
            }

            // Committed: the buffered response is now safe to release.
            context.Response.Body = originalBody;
            bufferedBody.Position = 0;
            await bufferedBody.CopyToAsync(originalBody, context.RequestAborted);
        }
        finally
        {
            context.Response.Body = originalBody;
            await bufferedBody.DisposeAsync();
        }

        // *** CRITICAL: reset the session‑level setting so pooled connections
        // do not carry the old tenant_id forward.  This must be executed on the
        // same connection that had the value set, otherwise the pool may retain
        // the setting in a different session.
        try
        {
            await using var resetCmd = connection.CreateCommand();
            resetCmd.CommandText = "SELECT set_config('app.tenant_id', NULL, true)";
            await resetCmd.ExecuteNonQueryAsync();
        }
        catch { /* best-effort */ }
    }

    private static bool IsAnonymous(PathString path) =>
        AnonymousPaths.Any(candidate => string.Equals(candidate, path, StringComparison.Ordinal));

    private static async Task<Guid> ResolveTenantAsync(
        NpgsqlConnection connection,
        string host,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "select tenant_id from domains where host = $1";
        command.Parameters.AddWithValue(host);

        var result = await command.ExecuteScalarAsync(cancellationToken);
        if (result is Guid tenantId)
        {
            return tenantId;
        }

        throw new TenantNotFoundException(host);
    }

    /// <summary>
    /// Rejects the request with the given status code. The reason (and any
    /// exception) is logged server-side only; the response carries the status
    /// code and an empty body, so no internal detail reaches the client.
    /// </summary>
    private async Task RejectAsync(
        HttpContext context,
        int statusCode,
        string reason,
        Exception? exception = null)
    {
        if (exception is not null)
        {
            _logger.LogError(
                exception, "Rejecting request with {StatusCode}: {Reason}", statusCode, reason);
        }
        else
        {
            _logger.LogWarning(
                "Rejecting request with {StatusCode}: {Reason}", statusCode, reason);
        }

        if (!context.Response.HasStarted)
        {
            context.Response.Clear();
            context.Response.StatusCode = statusCode;
            // Deliberately no body: status code only, never internal details.
        }
    }

    /// <summary>
    /// The commit failed, so the work was not stored: the buffered response is
    /// dropped. If the response has not started (it cannot have: it is still
    /// buffered) the client gets a 503 with no body; otherwise the connection is
    /// aborted rather than letting a 2xx through.
    /// </summary>
    private void RejectCommitFailure(HttpContext context, string host, Exception exception)
    {
        _logger.LogError(
            exception,
            "Committing the tenant transaction failed for host '{Host}'; the response was discarded.",
            host);

        if (context.Response.HasStarted)
        {
            context.Abort();
            return;
        }

        context.Response.Clear();
        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        // Status code only: the failure detail stays in the log.
    }

    private sealed class TenantNotFoundException(string host)
        : Exception($"No tenant is registered for host '{host}'.");
}
