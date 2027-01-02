using Npgsql;

namespace Bdaey.Api.Tenancy;

/// <summary>
/// Resolves the tenant from the Host header and scopes the whole request to it.
///
/// Rules (CLAUDE.md "Tenant isolation", 1-3 and 6):
/// - The host comes from the Host header, or — only for a server-side renderer holding the
///   shared token — from X-Bdaey-Tenant-Host (see InternalTenantHeader). A claim without the
///   token is ignored, so a browser can never choose a tenant.
/// - Exact host match against the `domains` table joined to its tenant:
///   lower-cased, port removed, no wildcards, no default tenant and no fallback.
/// - An unknown domain (host looked up, no row) is the only 404. Every other
///   failure (missing host/config, database error) is a 503 and is logged
///   server-side; the client never receives internal details. No default
///   tenant, no fallback database.
/// - A known domain whose tenant is not active is refused with 403 before any
///   transaction starts, so a blocked tenant costs no connection work beyond the
///   lookup. The response is the status code only; the tenant id and status are
///   logged server-side.
/// - The tenant id is set once, per transaction:
///   `select set_config('app.tenant_id', @id, true)` — local to the request's
///   transaction, so it dies with COMMIT/ROLLBACK and cannot leak through the
///   connection pool to the next request: the setting is transaction-local, so
///   COMMIT/ROLLBACK is the reset — no explicit reset is needed or done.
/// - The response is buffered until the transaction has committed, so the client
///   never receives a 2xx for work that was not stored: a failed commit discards
///   the buffered response and answers 503 with no internal detail.
/// - A 2xx commits. A 4xx rolls back, unless the request opted in through
///   <see cref="TenantSession.CommitOnClientError"/>, which only the failed-login
///   counter does: that write has to survive the 401 it belongs to.
/// - GET, HEAD and OPTIONS resolve the tenant and stop there: the lookup connection
///   is disposed, no transaction is started and the body is not buffered. Their reads
///   run in short READ ONLY transactions of their own (<see cref="TenantDb"/>) that
///   commit before the response is written.
/// </summary>
public sealed class TenantMiddleware
{
    /// <summary>
    /// <summary>
    /// active is served in full. read_only is served for safe methods and the three auth
    /// writes a locked-out shop still needs; everything else is a 403 that names the state.
    /// suspended and closed receive 403 before a transaction starts.
    /// </summary>
    /// is planned to allow reads rather than block access.
    /// </summary>
    private const string ActiveStatus = "active";

    /// <summary>
    /// Platform-level endpoints that run without a tenant. Anonymous endpoints
    /// are listed here explicitly and reviewed; everything else requires a tenant.
    /// </summary>
    private static readonly string[] AnonymousPaths = ["/", "/health", "/ready"];

    /// <summary>
    /// Paths that are not the tenant API at all. A product image is addressed by its key,
    /// not by the tenant: it needs no tenant, no session and no database, and resolving one
    /// here would make every image load a tenant lookup. The public onboarding routes are the
    /// platform's front door: they belong to no shop, and the endpoints themselves refuse a
    /// host that does resolve to one.
    /// </summary>
    private static readonly string[] AnonymousPrefixes = ["/images/", "/api/public/"];

    /// <summary>
    /// Upper bound for the commit itself. The commit is the point of no return,
    /// so it must not wait forever on a stuck database, and it must not be
    /// cancellable by the client.
    /// </summary>
    private static readonly TimeSpan CommitTimeout = TimeSpan.FromSeconds(30);

    private readonly RequestDelegate _next;
    private readonly IConfiguration _configuration;
    private readonly string _internalToken;
    private readonly ILogger<TenantMiddleware> _logger;

    public TenantMiddleware(
        RequestDelegate next,
        IConfiguration configuration,
        IHostEnvironment environment,
        ILogger<TenantMiddleware> logger)
    {
        _next = next;
        _configuration = configuration;
        _logger = logger;
        _internalToken = InternalTenantHeader.ResolveToken(configuration, environment.IsDevelopment());
    }

    public async Task InvokeAsync(
        HttpContext context,
        TenantSession session,
        Bdaey.Api.Platform.PlatformHostSettings platformSettings)
    {
        // The platform host is not a tenant and never resolves one: PlatformMiddleware
        // already decided this request belongs to the platform, and a tenant lookup
        // there would either fail or, worse, find a tenant whose domain happens to
        // equal the platform host.
        if (Bdaey.Api.Platform.PlatformHost.IsPlatformRequest(context, platformSettings.Host))
        {
            await _next(context);
            return;
        }

        if (IsAnonymous(context.Request.Path))
        {
            await _next(context);
            return;
        }

        // A server-side renderer cannot send a Host header, so the tenant it is rendering for
        // travels in a header of its own — trusted only with the shared secret, and ignored
        // entirely otherwise (see InternalTenantHeader). Everything else resolves from Host:
        // HostString.Host drops the port and keeps the case, so normalise both.
        var host = InternalTenantHeader.TrustedHost(context.Request, _internalToken)
            ?? context.Request.Host.Host.ToLowerInvariant();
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
        TenantResolution resolution;
        try
        {
            connection = new NpgsqlConnection(appConnectionString);
            await connection.OpenAsync(context.RequestAborted);

            resolution = await ResolveTenantAsync(connection, host, context.RequestAborted);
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

        // Status gate: the host resolves, but the tenant is not active. Refuse
        // before BeginTransactionAsync, so a blocked tenant costs no transaction.
        // The client gets the status code and an empty body; the tenant id and
        // its status stay in the server log.
        // Status gate: the host resolves, but the tenant is not active. Refuse
        // before BeginTransactionAsync, so a blocked tenant costs no transaction.
        // The client gets the status code; the tenant id and its status stay in the
        // server log.
        //
        // read_only is the exception: a shop behind on its bill still reads, and can still
        // log in, log out and change its password. Everything else - every write, the
        // storefront's orders included - is a 403 that names the state, so the owner can see
        // why the shop stopped working.
        if (!string.Equals(resolution.Status, ActiveStatus, StringComparison.Ordinal))
        {
            var readOnly = string.Equals(
                resolution.Status, Billing.TenantStatuses.ReadOnly, StringComparison.Ordinal);
            var suspended = string.Equals(
                resolution.Status, Billing.TenantStatuses.Suspended, StringComparison.Ordinal);

            // A shop that has stopped paying, or that we stopped, may still sign in, take its
            // own data and tell us it wants to leave. Refusing the exit would be a trap rather
            // than a bill: those are the only routes either state keeps.
            var authOrLeaving = IsReadOnlyAllowed(context.Request.Path) || IsLeaving(context.Request.Path);
            var allowed = authOrLeaving
                ? readOnly || suspended
                : readOnly && IsSafeMethod(context.Request.Method);

            if (!allowed)
            {
                await connection.DisposeAsync();

                if (readOnly)
                {
                    await RejectReadOnlyAsync(context, resolution.TenantId, host);
                }
                else
                {
                    await RejectAsync(
                        context, StatusCodes.Status403Forbidden,
                        $"Tenant '{resolution.TenantId}' for host '{host}' has status " +
                        $"'{resolution.Status}'; only '{ActiveStatus}' tenants are served.");
                }

                return;
            }
        }
        // longer needed: dispose it, record the tenant, and let the request do its
        // reads in short transactions of its own (TenantDb). No transaction, no
        // connection and no buffered body are held for the length of a read; the
        // commit-before-response guarantee only matters for writes, which take the
        // path below.
        if (IsSafeMethod(context.Request.Method))
        {
            await connection.DisposeAsync();
            session.Resolve(resolution.TenantId, host, resolution.Domains);
            await _next(context);
            return;
        }

        NpgsqlTransaction? transaction = null;
        try
        {
            transaction = await connection.BeginTransactionAsync(context.RequestAborted);
            await using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                // Use @tenantId instead of $1 for proper Npgsql parameter binding
                command.CommandText = "select set_config('app.tenant_id', @tenantId, true)";
                // set_config expects text parameters; passing Guid directly causes
                // "function set_config(unknown, uuid, boolean) does not exist" error.
                command.Parameters.AddWithValue("@tenantId", resolution.TenantId.ToString());
                await command.ExecuteNonQueryAsync(context.RequestAborted);
            }
        }
        catch (Exception exception)
        {
            // Dispose the connection even when the transaction could not start.
            // A cleanup failure must not turn the intended 503 into a 500.
            try
            {
                try
                {
                    if (transaction is not null)
                    {
                        await transaction.DisposeAsync();
                    }
                }
                finally
                {
                    await connection.DisposeAsync();
                }
            }
            catch (Exception cleanupException)
            {
                _logger.LogWarning(cleanupException, "Could not clean up the tenant connection for host '{Host}'.", host);
            }

            await RejectAsync(
                context, StatusCodes.Status503ServiceUnavailable,
                $"Could not begin or scope the tenant transaction for host '{host}'.", exception);
            return;
        }

        // The session takes ownership of connection + transaction; the request
        // scope disposes them after the response, returning them to the pool.
        session.Attach(connection, transaction, resolution.TenantId, host, resolution.Domains);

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
                // A 2xx commits; so does a 4xx that opted in, because the failed-login
                // counter has to survive the 401 it belongs to. Everything else —
                // every other 4xx and every 5xx — rolls back: nothing a client error
                // asked for should be stored.
                var shouldCommit = context.Response.StatusCode is >= 200 and < 300
                    || (session.CommitOnClientError && context.Response.StatusCode is >= 400 and < 500);

                if (shouldCommit)
                {
                    // PostgreSQL answers COMMIT in an aborted transaction with
                    // ROLLBACK, which Npgsql can accept without throwing. A query
                    // inside the transaction fails with 25P02 in that state.
                    await using var probe = connection.CreateCommand();
                    probe.Transaction = transaction;
                    probe.CommandText = "select 1";
                    await probe.ExecuteScalarAsync(commitTimeout.Token);

                    await session.CommitAsync(commitTimeout.Token);

                    // The commit is real. Anything that was waiting on it - the bytes of a
                    // deleted image - runs now, and a failure here is logged rather than turned
                    // into a failed response for work that is already stored.
                    try
                    {
                        await session.RunAfterCommitAsync();
                    }
                    catch (Exception afterCommitException)
                    {
                        _logger.LogWarning(
                            afterCommitException,
                            "After-commit work failed for host '{Host}'.", host);
                    }
                }
                else
                {
                    await session.RollbackAsync();
                }
            }
            catch (Exception exception)
            {
                // Do not release the buffered response on a failed check or commit.
                // A connection failure can leave the commit outcome unknown.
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

        // Nothing to reset here: set_config(..., true) was local to the transaction
        // that just committed, so this pooled connection cannot carry the old
        // tenant id into the next request.
    }

    /// <summary>
    /// The methods that cannot change anything, so they never need the request's
    /// transaction or its buffered response.
    /// </summary>
    private static bool IsSafeMethod(string method) =>
        HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method);

    private static bool IsAnonymous(PathString path) =>
        AnonymousPaths.Any(candidate => string.Equals(candidate, path, StringComparison.Ordinal))
        || AnonymousPrefixes.Any(prefix =>
            path.StartsWithSegments(prefix.TrimEnd('/'), StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Resolves the host to its tenant in one round trip: the id and the status
    /// the gate needs. An unknown host throws <see cref="TenantNotFoundException"/>,
    /// which is the only 404.
    /// </summary>
    private static async Task<TenantResolution> ResolveTenantAsync(
        NpgsqlConnection connection,
        string host,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            select t.id, t.status
            from domains d
            join tenants t on t.id = d.tenant_id
            where d.host = $1
            """;
        command.Parameters.AddWithValue(host);

        Guid tenantId;
        string status;
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken))
            {
                throw new TenantNotFoundException(host);
            }

            tenantId = reader.GetGuid(0);
            status = reader.GetString(1);
        }

        // The tenant's other host names, for the Origin allowlist. It is the same small
        // platform table the lookup above just read, one indexed query, and it runs before
        // any tenant transaction exists.
        await using var domainsCommand = connection.CreateCommand();
        domainsCommand.CommandText = """
            select host
            from domains
            where tenant_id = $1
            order by host
            """;
        domainsCommand.Parameters.AddWithValue(tenantId);

        var domains = new List<string>();
        await using (var domainsReader = await domainsCommand.ExecuteReaderAsync(cancellationToken))
        {
            while (await domainsReader.ReadAsync(cancellationToken))
            {
                domains.Add(domainsReader.GetString(0));
            }
        }

        return new TenantResolution(tenantId, status, domains);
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
    /// The pre-commit check or commit failed: the buffered response is discarded.
    /// If it has not started, the client gets a 503 with no body; otherwise the connection is
    /// aborted rather than letting a 2xx through.
    /// </summary>
    private void RejectCommitFailure(HttpContext context, string host, Exception exception)
    {
        _logger.LogError(
            exception,
            "Could not confirm the tenant transaction committed for host '{Host}'; the response was discarded.",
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

    /// <summary>
    /// The four writes a read-only shop may still make: log in, log out, change the password
    /// and reset it. Everything else waits until the invoice behind it is paid.
    /// </summary>
    /// <summary>
    /// The two routes a shop keeps whatever state it is in: its own data, and its way out.
    /// </summary>
    private static bool IsLeaving(PathString path) =>
        path.StartsWithSegments(Leaving.LeavingEndpoints.ExportPath, StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments(Leaving.LeavingEndpoints.DeletionRequestPath, StringComparison.OrdinalIgnoreCase);

    private static bool IsReadOnlyAllowed(PathString path) =>
        path.StartsWithSegments(Identity.IdentityEndpoints.LoginPath, StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments(Identity.IdentityEndpoints.LogoutPath, StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments(Identity.IdentityEndpoints.PasswordPath, StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments(Identity.IdentityEndpoints.ResetPath, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A write against a read-only shop. Unlike every other rejection this one carries a body:
    /// the code is what the shop's own screens read to explain themselves.
    /// </summary>
    private async Task RejectReadOnlyAsync(HttpContext context, Guid tenantId, string host)
    {
        _logger.LogWarning(
            "Rejecting a write for tenant '{TenantId}' on host '{Host}': the shop is read_only.",
            tenantId, host);

        if (context.Response.HasStarted)
        {
            context.Abort();
            return;
        }

        context.Response.Clear();
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsync("""{"error":"read_only"}""");
    }

    /// <summary>What the host resolved to: the tenant and the status the gate checks.</summary>
    private readonly record struct TenantResolution(
        Guid TenantId,
        string Status,
        IReadOnlyList<string> Domains);

    private sealed class TenantNotFoundException(string host)
        : Exception($"No tenant is registered for host '{host}'.");
}