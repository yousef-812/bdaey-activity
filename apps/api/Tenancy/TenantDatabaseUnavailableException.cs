using Microsoft.AspNetCore.Diagnostics;

namespace Bdaey.Api.Tenancy;

/// <summary>
/// The tenant database could not be reached, or a connection could not be held. It is
/// mapped to the same empty 503 the rest of the pipeline uses for a server-side
/// database failure, so a read path failure looks exactly like a write path failure and
/// leaks nothing.
/// </summary>
public sealed class TenantDatabaseUnavailableException(string message, Exception innerException)
    : Exception(message, innerException);

/// <summary>
/// Turns <see cref="TenantDatabaseUnavailableException"/> into that empty 503. A query
/// the server answered is not this: only an unreachable or exhausted database is.
/// </summary>
public sealed class TenantDatabaseUnavailableExceptionHandler(
    ILogger<TenantDatabaseUnavailableExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        if (exception is not TenantDatabaseUnavailableException unavailable)
        {
            return false;
        }

        logger.LogError(unavailable, "The tenant database is unreachable; answering 503 with no body.");

        if (httpContext.Response.HasStarted)
        {
            // A read streams straight to the client, so a failure after the first byte
            // cannot be turned into a clean status any more: cut the connection rather
            // than let a truncated body pass for a complete one.
            httpContext.Abort();
            return true;
        }

        httpContext.Response.Clear();
        httpContext.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        // Status code only: the failure detail stays in the log.
        return true;
    }
}
