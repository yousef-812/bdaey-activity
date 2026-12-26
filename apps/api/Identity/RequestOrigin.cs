namespace Bdaey.Api.Identity;

/// <summary>
/// Origin checking for state-changing requests. A browser always sends Origin on a
/// cross-site POST, so a mismatch means a cross-site request and is refused. A
/// request with no Origin header at all is not a browser form post (curl, a
/// server-side client, the tests), and the CSRF token is what protects those.
///
/// Only scheme, host and port are compared. X-Forwarded-Host is never trusted
/// anywhere in this application: the Host header is what picks the tenant.
/// </summary>
public static class RequestOrigin
{
    public static bool Matches(HttpRequest request)
    {
        var header = request.Headers.Origin.ToString();
        if (string.IsNullOrEmpty(header))
        {
            return true;
        }

        // "null" (sandboxed frame, data: URL) and anything unparseable are refused.
        if (!Uri.TryCreate(header, UriKind.Absolute, out var origin))
        {
            return false;
        }

        if (!string.Equals(origin.Host, request.Host.Host, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(origin.Scheme, request.Scheme, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var requestPort = request.Host.Port ?? DefaultPort(request.Scheme);
        var originPort = origin.IsDefaultPort ? DefaultPort(origin.Scheme) : origin.Port;
        return requestPort == originPort;
    }

    private static int DefaultPort(string scheme) =>
        string.Equals(scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ? 443 : 80;
}
