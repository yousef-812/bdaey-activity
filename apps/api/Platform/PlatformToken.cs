using System.Security.Cryptography;
using System.Text;

namespace Bdaey.Api.Platform;

/// <summary>
/// Platform session and recovery-code tokens. A raw token only ever exists in the
/// response that hands it over; the database stores the SHA-256 of it, so a database
/// copy is not a set of usable sessions.
/// </summary>
public static class PlatformToken
{
    /// <summary>32 bytes of randomness, base64url, no padding.</summary>
    public static string Create() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
        .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));
}
