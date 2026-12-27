namespace Bdaey.Api.Platform;

/// <summary>
/// The platform host: the one host name the platform administration runs on, and the
/// answer to "is this request a platform request".
///
/// The split is decided by the Host header alone, before anything else looks at the
/// request: a platform request never resolves a tenant, and a tenant request never
/// reaches a platform endpoint. That is why this is a plain helper over configuration
/// rather than a service the pipeline has to remember to consult.
/// </summary>
public sealed record PlatformHostSettings(string Host);

public static class PlatformHost
{
    public const string ConfigurationName = "BDAEY_PLATFORM_HOST";

    /// <summary>
    /// Development default, and only in Development: admin.localhost. Outside
    /// Development the host is required and startup fails without it, because a
    /// fallback host would be a way in that nobody configured.
    /// </summary>
    public const string DevelopmentDefault = "admin.localhost";

    /// <summary>The path every platform endpoint lives under.</summary>
    public const string PathPrefix = "/api/platform";

    /// <summary>
    /// Paths that answer on any host and need no tenant: the probe and the root.
    /// They are the same list TenantMiddleware treats as anonymous.
    /// </summary>
    private static readonly string[] HostNeutralPaths = ["/", "/health", "/ready"];

    public static string Resolve(IConfiguration configuration, IHostEnvironment environment)
    {
        var configured = configuration[ConfigurationName];

        if (!string.IsNullOrWhiteSpace(configured))
        {
            var host = configured.Trim().ToLowerInvariant();
            if (host.Contains('/') || host.Contains(':') || host.Contains(' ', StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"{ConfigurationName} must be a bare host name such as admin.example.com, not '{configured}'.");
            }

            return host;
        }

        if (environment.IsDevelopment())
        {
            return DevelopmentDefault;
        }

        throw new InvalidOperationException(
            $"{ConfigurationName} is not set. It is required outside Development: it is the only host the " +
            "platform administration answers on, and a default would answer somewhere nobody chose.");
    }

    /// <summary>The request's host, lower-cased and without its port.</summary>
    public static string RequestHost(HttpContext context) =>
        context.Request.Host.Host.ToLowerInvariant();

    public static bool IsPlatformRequest(HttpContext context, string platformHost) =>
        string.Equals(RequestHost(context), platformHost, StringComparison.Ordinal);

    public static bool IsPlatformPath(PathString path) =>
        path.StartsWithSegments(PathPrefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>True for the paths that are answered on any host: / and /health.</summary>
    public static bool IsHostNeutralPath(PathString path) =>
        HostNeutralPaths.Any(candidate => string.Equals(candidate, path.Value, StringComparison.Ordinal));

    /// <summary>
    /// True when the platform host may not answer this path: the platform host serves
    /// the platform API and the host-neutral probes, and nothing else. A tenant route
    /// on the platform host is a 404, not a redirect and not a tenant.
    /// </summary>
    public static bool IsRefusedOnPlatformHost(PathString path) =>
        !IsPlatformPath(path) && !IsHostNeutralPath(path);
}
