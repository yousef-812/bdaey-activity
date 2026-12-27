namespace Bdaey.Api;

/// <summary>
/// The response headers a browser needs from an API, and nothing that would let one
/// render this origin as a page: no framing, no sniffing, no referrer, no scripts, no
/// forms. HSTS is added outside Development only, because a developer machine served over
/// plain HTTP must not be pinned to HTTPS for a year by its own browser.
///
/// It runs first in the pipeline, so a rejected request (a 404 for a host that is not
/// this one, a 403, an unhandled 500) carries the same headers as a served one.
/// </summary>
public sealed class SecurityHeadersMiddleware
{
    private const string ContentSecurityPolicy =
        "default-src 'none'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";

    private readonly RequestDelegate _next;
    private readonly bool _hsts;

    public SecurityHeadersMiddleware(RequestDelegate next, IHostEnvironment environment) =>
        (_next, _hsts) = (next, !environment.IsDevelopment());

    public async Task InvokeAsync(HttpContext context)
    {
        var headers = context.Response.Headers;

        headers["X-Content-Type-Options"] = "nosniff";
        headers["X-Frame-Options"] = "DENY";
        headers["Referrer-Policy"] = "no-referrer";
        headers["Cross-Origin-Opener-Policy"] = "same-origin";
        headers["Cross-Origin-Resource-Policy"] = "same-origin";
        headers["Content-Security-Policy"] = ContentSecurityPolicy;

        if (_hsts)
        {
            // One year, subdomains included: a tenant host is a subdomain.
            headers["Strict-Transport-Security"] = "max-age=31536000; includeSubDomains";
        }

        await _next(context);
    }
}
