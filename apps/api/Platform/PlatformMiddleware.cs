using Npgsql;

namespace Bdaey.Api.Platform;

/// <summary>
/// The host split, and the platform request's transaction.
///
/// Two gates, both answered with 404 rather than 403 so a host name or a path cannot be
/// probed for existence:
/// - on the platform host, only /api/platform and the host-neutral probes exist; a
///   tenant route there is 404 and never resolves a tenant;
/// - on any other host, /api/platform does not exist.
///
/// On the platform host a safe request is only marked resolved: its reads run in short
/// transactions of their own. Every other platform request holds one connection and one
/// transaction, and its response is buffered until that transaction commits, so a 2xx
/// can never describe work that was not stored. This mirrors TenantMiddleware on
/// purpose; the difference is that no tenant is resolved and none is set.
/// </summary>
public sealed class PlatformMiddleware
{
    private static readonly TimeSpan CommitTimeout = TimeSpan.FromSeconds(30);

    private readonly RequestDelegate _next;
    private readonly IConfiguration _configuration;
    private readonly ILogger<PlatformMiddleware> _logger;
    private readonly string _platformHost;

    public PlatformMiddleware(
        RequestDelegate next,
        IConfiguration configuration,
        PlatformHostSettings settings,
        ILogger<PlatformMiddleware> logger)
    {
        _next = next;
        _configuration = configuration;
        _logger = logger;
        _platformHost = settings.Host;
    }

    public async Task InvokeAsync(HttpContext context, PlatformRequestSession session)
    {
        var isPlatformRequest = PlatformHost.IsPlatformRequest(context, _platformHost);
        var isPlatformPath = PlatformHost.IsPlatformPath(context.Request.Path);

        if (isPlatformRequest && PlatformHost.IsRefusedOnPlatformHost(context.Request.Path))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        if (!isPlatformRequest)
        {
            if (isPlatformPath)
            {
                // The platform API exists on the platform host only.
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            await _next(context);
            return;
        }

        if (PlatformHost.IsHostNeutralPath(context.Request.Path))
        {
            await _next(context);
            return;
        }

        if (IsSafeMethod(context.Request.Method))
        {
            session.Resolve(_platformHost);
            await _next(context);
            return;
        }

        var connectionString = _configuration.GetConnectionString("Platform");
        if (string.IsNullOrEmpty(connectionString))
        {
            Reject(context, "Connection string 'Platform' is not configured.");
            return;
        }

        NpgsqlConnection? connection = null;
        NpgsqlTransaction? transaction = null;
        try
        {
            connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync(context.RequestAborted);
            transaction = await connection.BeginTransactionAsync(context.RequestAborted);
        }
        catch (Exception exception)
        {
            try
            {
                if (transaction is not null)
                {
                    await transaction.DisposeAsync();
                }

                if (connection is not null)
                {
                    await connection.DisposeAsync();
                }
            }
            catch (Exception cleanupException)
            {
                _logger.LogWarning(cleanupException, "Could not clean up the platform connection.");
            }

            Reject(context, "Could not begin the platform transaction.", exception);
            return;
        }

        session.Attach(connection, transaction, _platformHost);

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

            using var commitTimeout = new CancellationTokenSource(CommitTimeout);
            try
            {
                var shouldCommit = context.Response.StatusCode is >= 200 and < 300
                    || (session.CommitOnClientError && context.Response.StatusCode is >= 400 and < 500);

                if (shouldCommit)
                {
                    await using var probe = connection.CreateCommand();
                    probe.Transaction = transaction;
                    probe.CommandText = "select 1";
                    await probe.ExecuteScalarAsync(commitTimeout.Token);

                    await session.CommitAsync(commitTimeout.Token);
                }
                else
                {
                    await session.RollbackAsync();
                }
            }
            catch (Exception exception)
            {
                await session.RollbackAsync();
                Reject(context, "The platform transaction could not be committed.", exception);
                return;
            }

            context.Response.Body = originalBody;
            bufferedBody.Position = 0;
            await bufferedBody.CopyToAsync(originalBody, context.RequestAborted);
        }
        finally
        {
            context.Response.Body = originalBody;
            await bufferedBody.DisposeAsync();
        }
    }

    private static bool IsSafeMethod(string method) =>
        HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method);

    private void Reject(HttpContext context, string reason, Exception? exception = null)
    {
        if (exception is null)
        {
            _logger.LogError("Platform request rejected: {Reason}", reason);
        }
        else
        {
            _logger.LogError(exception, "Platform request rejected: {Reason}", reason);
        }

        context.Response.Clear();
        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
    }
}
