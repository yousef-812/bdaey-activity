namespace Bdaey.Api.Identity;

/// <summary>
/// Double-submit defence for every state-changing request that carries a session:
/// the X-CSRF-Token header must equal HMAC(key, "csrf:" + session token), compared in
/// constant time, and an Origin header that is present must match the request.
///
/// Requests without a session are not checked here, and login is exempt even when an
/// old session cookie is still in the browser: it carries no session of its own, it
/// keeps its own Origin and JSON content-type checks, and a successful login revokes
/// the session that cookie pointed at. Without the exemption, re-logging in — or
/// switching user on a shared device — would fail with 403.
///
/// The middleware runs after authentication, because it needs the session, and before
/// authorization, so a request is never authorized on a forged one.
/// </summary>
public sealed class CsrfProtectionMiddleware
{
    public const string HeaderName = "X-CSRF-Token";

    private readonly RequestDelegate _next;
    private readonly CsrfKey _csrfKey;
    private readonly string _platformHost;

    public CsrfProtectionMiddleware(
        RequestDelegate next,
        CsrfKey csrfKey,
        Platform.PlatformHostSettings platformSettings)
    {
        _next = next;
        _csrfKey = csrfKey;
        _platformHost = platformSettings.Host;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        if (IsSafeMethod(context.Request.Method) ||
            IsTokenExempt(context.Request.Path) ||
            context.User.Identity?.IsAuthenticated is not true)
        {
            await _next(context);
            return;
        }

        // An endpoint can say that its callers have no session to take a token from - the
        // guest storefront is the only one. The token check is skipped for exactly those
        // endpoints and the Origin check is not: a form on another site still cannot post.
        if (context.GetEndpoint()?.Metadata.GetMetadata<Storefront.ICsrfExempt>() is not null)
        {
            if (!RequestOrigin.Matches(context.Request))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            await _next(context);
            return;
        }

        // Which cookie and which derivation this request uses is decided by the host,
        // the same way the authentication scheme is: a platform request is checked
        // against the platform cookie and the platform prefix, a tenant request against
        // the tenant ones. Neither token can satisfy the other.
        var isPlatform = Platform.PlatformHost.IsPlatformRequest(context, _platformHost);
        var cookieName = isPlatform ? Platform.PlatformSessionCookie.Name : SessionCookie.Name;
        var prefix = isPlatform ? Platform.PlatformSessionCookie.CsrfPrefix : CsrfTokens.DefaultPrefix;

        var sessionToken = context.Request.Cookies[cookieName];
        var provided = context.Request.Headers[HeaderName].ToString();

        var accepted =
            !string.IsNullOrEmpty(sessionToken) &&
            !string.IsNullOrEmpty(provided) &&
            RequestOrigin.Matches(context.Request) &&
            CsrfTokens.FixedTimeEquals(CsrfTokens.Compute(_csrfKey.Key, sessionToken, prefix), provided);

        if (!accepted)
        {
            // Status code only: which check failed is not the client's business.
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        await _next(context);
    }

    /// <summary>
    /// Requests that are let through without a token even when the browser still holds a
    /// session: login, which revokes the session that cookie pointed at anyway, and the
    /// reset link, which arrives in a mail client and is used by someone who may well be
    /// signed in in the same browser. Each does the checks the token would have covered
    /// itself: JSON only, and an Origin that is this very host.
    /// </summary>
    private static bool IsTokenExempt(PathString path) =>
        path.Equals(IdentityEndpoints.LoginPath, StringComparison.OrdinalIgnoreCase) ||
        path.Equals(IdentityEndpoints.ResetPath, StringComparison.OrdinalIgnoreCase) ||
        path.Equals(Platform.PlatformEndpoints.LoginPath, StringComparison.OrdinalIgnoreCase);

    private static bool IsSafeMethod(string method) =>
        HttpMethods.IsGet(method) ||
        HttpMethods.IsHead(method) ||
        HttpMethods.IsOptions(method) ||
        HttpMethods.IsTrace(method);
}
