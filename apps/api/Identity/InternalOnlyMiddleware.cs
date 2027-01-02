using System.Security.Cryptography;
using System.Text;
using Bdaey.Api.Tenancy;

namespace Bdaey.Api.Identity;

/// <summary>
/// The API is not browser-facing.
///
/// When the front end runs somewhere else (a Vercel project) and the API runs here, the
/// only caller the API has is the front end's own server code. Every browser request
/// reaches the API through that front end, which adds the shared token and the tenant
/// host. Nothing else should ever get in.
///
/// So every request must carry <c>X-Bdaey-Internal</c> and it must equal
/// BDAEY_INTERNAL_TOKEN, compared in constant time. A request without it, or with the
/// wrong value, is a 401 before any tenant lookup, any rate limiter bucket, any database
/// connection and any session work.
///
/// Three paths are exempt: <c>/health</c> and <c>/ready</c>, because the platform's own probes
/// call them, and <c>/</c>, the greeting that was already anonymous before this existed. None
/// of them says anything about a tenant or about configuration.
///
/// The token is never logged: not the value, not a prefix, not a length. The only thing
/// written is that a request was refused and where it was aimed.
///
/// Rotating the token: generate a new one (<c>openssl rand -base64 48</c>), set it on
/// the API (<c>fly secrets set</c>, which restarts the Machines) and on the front end in
/// the same move, then redeploy the front end. The two must hold the same value: while
/// they differ, every shop renders as unavailable. The API refuses the old value the
/// moment it restarts, so rotate when a short outage is acceptable, not mid-demo.
/// </summary>
public sealed class InternalOnlyMiddleware
{
    /// <summary>The header the front end presents. The same name carries the tenant host.</summary>
    public const string HeaderName = InternalTenantHeader.SecretName;

    private static readonly string[] AnonymousPaths = ["/", "/health", "/ready"];

    private readonly RequestDelegate _next;
    private readonly byte[] _expected;
    private readonly ILogger<InternalOnlyMiddleware> _logger;

    public InternalOnlyMiddleware(
        RequestDelegate next,
        IConfiguration configuration,
        IHostEnvironment environment,
        ILogger<InternalOnlyMiddleware> logger)
    {
        _next = next;
        _logger = logger;

        // Resolved once, at startup: a deployment without it stops here rather than
        // serving every request as a 401. Development falls back to the documented
        // default, which is what a developer machine and the tests use.
        _expected = Encoding.UTF8.GetBytes(
            InternalTenantHeader.ResolveToken(configuration, environment.IsDevelopment()));
    }

    public async Task InvokeAsync(HttpContext context)
    {
        if (IsAnonymous(context.Request.Path))
        {
            await _next(context);
            return;
        }

        var presented = context.Request.Headers[HeaderName].ToString();
        if (presented.Length == 0 ||
            !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(presented), _expected))
        {
            // The status code and the path only. The presented value never reaches a log.
            _logger.LogWarning(
                "Refused {Method} {Path}: it did not carry the internal token.",
                context.Request.Method,
                context.Request.Path.Value);

            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        await _next(context);
    }

    private static bool IsAnonymous(PathString path)
    {
        foreach (var anonymous in AnonymousPaths)
        {
            if (path.Equals(anonymous, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
