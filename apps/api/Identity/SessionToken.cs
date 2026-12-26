using System.Security.Cryptography;
using System.Text;

namespace Bdaey.Api.Identity;

/// <summary>
/// The session token is the only secret the browser holds: 32 random bytes,
/// base64url encoded, in the __Host-bdaey_session cookie. The database only ever
/// sees its SHA-256 (sessions.token_hash), so a dump of the table does not hand out
/// live sessions.
/// </summary>
public static class SessionToken
{
    private const int TokenBytes = 32;

    public static string Create() => Base64UrlEncode(RandomNumberGenerator.GetBytes(TokenBytes));

    public static byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
