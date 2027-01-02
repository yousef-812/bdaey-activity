using Bdaey.Api.Platform;
using Bdaey.Api.Tenancy;

namespace Bdaey.Api.Identity;

/// <summary>
/// Origin checking for state-changing requests. A browser always sends Origin on a
/// cross-site POST, so an Origin that is not one of the tenant's own host names is a
/// cross-site request and is refused. A request with no Origin header at all is not a
/// browser form post (curl, a server-side renderer, the tests), and the CSRF token is
/// what protects those.
///
/// The allowlist is the tenant's own domains, read from the database by
/// <see cref="TenantMiddleware"/> for the tenant this request resolved to, plus the
/// platform host for a platform request. It is not the Host header: when a front end on
/// another host proxies the browser's request here, Host is the API's own address and
/// says nothing about who the browser was talking to. The Origin header is the browser's
/// own statement of that, and the database is what decides whether the statement names a
/// host this tenant actually answers on.
///
/// Only https origins are accepted outside Development. The scheme comes from the Origin
/// itself rather than from the connection: the API sits behind a proxy that terminates
/// TLS, so its own request scheme is http and comparing the two would refuse every login.
/// Development accepts http as well, because the local stack serves http on localhost.
/// </summary>
public static class RequestOrigin
{
    public static bool Matches(HttpContext context)
    {
        var header = context.Request.Headers.Origin.ToString();
        if (string.IsNullOrEmpty(header))
        {
            return true;
        }

        // "null" (sandboxed frame, data: URL) and anything unparseable are refused.
        if (!Uri.TryCreate(header, UriKind.Absolute, out var origin))
        {
            return false;
        }

        var isHttps = string.Equals(origin.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
        var isHttp = string.Equals(origin.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase);
        if (!isHttps && !isHttp)
        {
            return false;
        }

        var isDevelopment = context.RequestServices
            .GetService(typeof(IWebHostEnvironment)) is IWebHostEnvironment environment &&
            environment.IsDevelopment();

        if (isHttp && !isDevelopment)
        {
            return false;
        }

        // The edge serves 443 (and 80 in Development) and nothing else, so an Origin
        // naming another port is not one of ours whatever its host says.
        if (!origin.IsDefaultPort)
        {
            var expectedPort = isHttps ? 443 : 80;
            if (origin.Port != expectedPort)
            {
                return false;
            }
        }

        var host = origin.Host.ToLowerInvariant();

        return IsTenantHost(context, host) || IsPlatformHost(context, host);
    }

    /// <summary>A host the resolved tenant answers on, from the database.</summary>
    private static bool IsTenantHost(HttpContext context, string host)
    {
        if (context.RequestServices.GetService(typeof(TenantSession)) is not TenantSession session ||
            !session.IsResolved)
        {
            return false;
        }

        foreach (var domain in session.Domains)
        {
            if (string.Equals(domain, host, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The one host the platform administration answers on.</summary>
    private static bool IsPlatformHost(HttpContext context, string host)
    {
        if (context.RequestServices.GetService(typeof(PlatformHostSettings)) is not PlatformHostSettings settings)
        {
            return false;
        }

        return string.Equals(host, settings.Host, StringComparison.OrdinalIgnoreCase);
    }
}
