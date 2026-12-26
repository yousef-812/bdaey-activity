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
    private const string Prefix = "csrf:";

    public static string Compute(byte[] key, string sessionToken)
    {
        using var hmac = new HMACSHA256(key);
        return Base64UrlEncode(hmac.ComputeHash(Encoding.UTF8.GetBytes(Prefix + sessionToken)));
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
