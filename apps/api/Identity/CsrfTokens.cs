using System.Security.Cryptography;
using System.Text;

namespace Bdaey.Api.Identity;

/// <summary>
/// CSRF token = base64url(HMAC-SHA256(server key, "csrf:" + session token)).
///
/// Deriving it from the session token means the server stores nothing extra: only a
/// client that already holds the session cookie can produce the matching header, and
/// a cross-site form post cannot read the cookie to compute it.
/// </summary>
public static class CsrfTokens
{
    /// <summary>The tenant prefix. The platform has its own, so a token cannot cross.</summary>
    public const string DefaultPrefix = "csrf:";

    public static string Compute(byte[] key, string sessionToken) =>
        Compute(key, sessionToken, DefaultPrefix);

    /// <summary>
    /// The same derivation with an explicit prefix. The platform uses a different one,
    /// so a CSRF token minted for a tenant session is worthless on a platform session
    /// even when the two cookies happen to hold the same string.
    /// </summary>
    public static string Compute(byte[] key, string sessionToken, string prefix)
    {
        using var hmac = new HMACSHA256(key);
        return Base64UrlEncode(hmac.ComputeHash(Encoding.UTF8.GetBytes(prefix + sessionToken)));
    }

    /// <summary>
    /// Constant-time comparison. Only the length short-circuits; the bytes never do.
    /// </summary>
    public static bool FixedTimeEquals(string expected, string provided) =>
        CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(expected),
            Encoding.UTF8.GetBytes(provided));

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
