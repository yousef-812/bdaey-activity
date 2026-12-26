namespace Bdaey.Api.Identity;

/// <summary>
/// The session cookie. The __Host- prefix is the point: a browser only accepts such
/// a cookie with Secure, Path=/ and no Domain, so a sibling tenant subdomain cannot
/// set or overwrite it for another tenant. Secure is set always and is never relaxed,
/// not in Development and not in tests: both run over HTTPS instead. The cookie
/// carries the raw token; the database only stores its hash.
/// </summary>
public static class SessionCookie
{
    public const string Name = "__Host-bdaey_session";

    public static CookieOptions Options() => new()
    {
        Secure = true,
        HttpOnly = true,
        SameSite = SameSiteMode.Lax,
        Path = "/",
        Domain = null,
        IsEssential = true,
    };

    /// <summary>
    /// The same attributes the cookie was set with. A deletion that dropped Path or
    /// Secure would not match the stored cookie and would leave the session in place.
    /// </summary>
    public static CookieOptions DeletionOptions() => new()
    {
        Secure = true,
        HttpOnly = true,
        SameSite = SameSiteMode.Lax,
        Path = "/",
    };
}
