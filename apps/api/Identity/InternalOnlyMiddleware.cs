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
    private readonly IReadOnlyList<Microsoft.AspNetCore.HttpOverrides.IPNetwork> _proxies;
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

        // The other way in, and only where a deployment names it: the proxy that already
        // fronts this API. In the compose stack that is nginx on its fixed address, which
        // serves the browser directly and strips the two internal headers on the way in; on
        // Fly nothing is named, because Fly's proxy has no fixed address, so the token is the
        // only way in there.
        _proxies = TrustedProxies.Read(configuration)
            .Select(entry => Microsoft.AspNetCore.HttpOverrides.IPNetwork.Parse(
                entry.Contains('/', StringComparison.Ordinal)
                    ? entry
                    : entry + (entry.Contains(':', StringComparison.Ordinal) ? "/128" : "/32")))
            .ToList();
    }

    public async Task InvokeAsync(HttpContext context)
    {
        if (IsAnonymous(context.Request.Path))
        {
            await _next(context);
            return;
        }

        if (IsFromATrustedProxy(context))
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

    /// <summary>
    /// True when the request comes from an address the deployment named in
    /// BDAEY_KNOWN_PROXIES. That setting is already the list of peers whose forwarded
    /// headers this API believes; a peer on it is the edge, and the edge is the one caller
    /// that may reach the API without the token. With the setting empty, as it is on Fly,
    /// nothing is exempt and the token is the only way in.
    /// </summary>
    private bool IsFromATrustedProxy(HttpContext context)
    {
        if (_proxies.Count == 0 || context.Connection.RemoteIpAddress is not { } remote)
        {
            return false;
        }

        // A dual-stack listener reports an IPv4 peer as ::ffff:a.b.c.d, which no IPv4
        // network contains. Normalise before matching.
        if (remote.IsIPv4MappedToIPv6)
        {
            remote = remote.MapToIPv4();
        }

        foreach (var proxy in _proxies)
        {
            if (proxy.Contains(remote))
            {
                return true;
            }
        }

        return false;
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
