using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Bdaey.Api.Platform;

public static class PlatformAuthenticationDefaults
{
    /// <summary>The platform session scheme: the __Host-bdaey_admin cookie.</summary>
    public const string Scheme = "BdaeyPlatformSession";

    /// <summary>
    /// The scheme every policy names. It forwards to the tenant scheme or the platform
    /// scheme by host before anything is authenticated, which is what keeps the two
    /// cookies from ever being read on the wrong host.
    /// </summary>
    public const string HostPolicyScheme = "BdaeyHost";
}

/// <summary>The platform session cookie, and the CSRF material derived from it.</summary>
public static class PlatformSessionCookie
{
    /// <summary>
    /// A __Host- cookie, so a browser only accepts it with Secure, Path=/ and no
    /// Domain: no subdomain of the platform host can set or overwrite it.
    /// </summary>
    public const string Name = "__Host-bdaey_admin";

    /// <summary>
    /// The CSRF derivation prefix. It differs from the tenant one on purpose: a token
    /// minted for a tenant session can never be replayed against a platform session.
    /// </summary>
    public const string CsrfPrefix = "admin-csrf:";

    public static CookieOptions Options() => new()
    {
        Secure = true,
        HttpOnly = true,
        SameSite = SameSiteMode.Lax,
        Path = "/",
        Domain = null,
        IsEssential = true,
    };

    public static CookieOptions DeletionOptions() => new()
    {
        Secure = true,
        HttpOnly = true,
        SameSite = SameSiteMode.Lax,
        Path = "/",
    };
}

/// <summary>Claims the platform principal carries.</summary>
public static class PlatformClaims
{
    public const string MfaPassed = "bdaey:mfa_passed";
}

/// <summary>
/// Resolves the __Host-bdaey_admin cookie to a platform administrator.
///
/// It only ever answers on the platform host, and the policy scheme is what decides
/// that; the check here is the second line. A session that has not passed the TOTP step
/// still authenticates, because the TOTP endpoints need to know who is asking: the
/// policies are what refuse everything else to it.
/// </summary>
public sealed class PlatformAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    private readonly PlatformRequestSession _session;
    private readonly PlatformStore _store;
    private readonly string _platformHost;

    public PlatformAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder,
        PlatformRequestSession session,
        PlatformStore store,
        PlatformHostSettings settings)
        : base(options, logger, encoder)
    {
        _session = session;
        _store = store;
        _platformHost = settings.Host;
    }

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!PlatformHost.IsPlatformRequest(Context, _platformHost) || !_session.IsResolved)
        {
            return AuthenticateResult.NoResult();
        }

        var token = Request.Cookies[PlatformSessionCookie.Name];
        if (string.IsNullOrEmpty(token))
        {
            return AuthenticateResult.NoResult();
        }

        var found = await _store.FindSessionAsync(PlatformToken.Hash(token), Context.RequestAborted);
        if (found is null)
        {
            return AuthenticateResult.NoResult();
        }

        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, found.AdminId.ToString()),
            new Claim(ClaimTypes.Email, found.Email),
            new Claim(ClaimTypes.Name, found.Email),
            new Claim(ClaimTypes.Role, "platform_admin"),
            new Claim(PlatformClaims.MfaPassed, found.MfaPassed ? "true" : "false"),
        ], PlatformAuthenticationDefaults.Scheme);

        return AuthenticateResult.Success(
            new AuthenticationTicket(new ClaimsPrincipal(identity), PlatformAuthenticationDefaults.Scheme));
    }
}
