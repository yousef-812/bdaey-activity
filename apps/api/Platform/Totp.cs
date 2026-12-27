using System.Security.Cryptography;
using System.Text;

namespace Bdaey.Api.Platform;

/// <summary>
/// TOTP as RFC 6238 defines it: HMAC-SHA1, 30-second steps, 6 digits, and a window of
/// one step either side so a clock that is a few seconds off still works.
///
/// Written here rather than taken from a package: it is forty lines of specified
/// arithmetic, it has published test vectors, and a dependency in the authentication
/// path of the platform is a dependency to audit. The vectors from the RFC are a test.
/// </summary>
public static class Totp
{
    public const int StepSeconds = 30;

    public const int Digits = 6;

    /// <summary>One step back and one forward: 30 to 60 seconds of clock tolerance.</summary>
    public const int WindowSteps = 1;

    /// <summary>A 160-bit secret, the size RFC 4226 recommends for HMAC-SHA1.</summary>
    public const int SecretBytes = 20;

    public static string CreateSecret() => Base32.Encode(RandomNumberGenerator.GetBytes(SecretBytes));

    public static long StepAt(DateTimeOffset at) => at.ToUnixTimeSeconds() / StepSeconds;

    /// <summary>
    /// The code for one step. <paramref name="digits"/> is a parameter so the published
    /// RFC vectors, which are 8 digits, can be verified against this implementation.
    /// </summary>
    public static string Compute(string base32Secret, long step, int digits = Digits)
    {
        var key = Base32.Decode(base32Secret);
        Span<byte> counter = stackalloc byte[8];
        System.Buffers.Binary.BinaryPrimitives.WriteInt64BigEndian(counter, step);

        Span<byte> hash = stackalloc byte[20];
        HMACSHA1.HashData(key, counter, hash);

        // Dynamic truncation, RFC 4226 section 5.4.
        var offset = hash[^1] & 0x0f;
        var binary = ((hash[offset] & 0x7f) << 24)
                     | ((hash[offset + 1] & 0xff) << 16)
                     | ((hash[offset + 2] & 0xff) << 8)
                     | (hash[offset + 3] & 0xff);

        var code = binary % (int)Math.Pow(10, digits);
        return code.ToString($"D{digits}", System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Accepts a code from the current step, one step back or one step forward, and
    /// reports which step matched so the caller can refuse to accept that step twice.
    /// The comparison is constant time.
    /// </summary>
    public static bool TryVerify(string base32Secret, string code, DateTimeOffset now, out long matchedStep)
    {
        matchedStep = 0;
        var trimmed = code.Trim();
        if (trimmed.Length != Digits || !trimmed.All(char.IsAsciiDigit))
        {
            return false;
        }

        var current = StepAt(now);
        for (var offset = -WindowSteps; offset <= WindowSteps; offset++)
        {
            var step = current + offset;
            var expected = Compute(base32Secret, step);
            if (CryptographicOperations.FixedTimeEquals(
                    Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(trimmed)))
            {
                matchedStep = step;
                return true;
            }
        }

        return false;
    }

    /// <summary>The otpauth:// URI an authenticator app scans.</summary>
    public static string OtpAuthUri(string issuer, string account, string base32Secret) =>
        $"otpauth://totp/{Uri.EscapeDataString(issuer)}:{Uri.EscapeDataString(account)}" +
        $"?secret={base32Secret}&issuer={Uri.EscapeDataString(issuer)}" +
        $"&algorithm=SHA1&digits={Digits}&period={StepSeconds}";

    /// <summary>Base32 (RFC 4648, no padding), the encoding authenticator apps take.</summary>
    public static class Base32
    {
        private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

        public static string Encode(ReadOnlySpan<byte> data)
        {
            var output = new StringBuilder((data.Length * 8 + 4) / 5);
            var buffer = 0;
            var bits = 0;

            foreach (var value in data)
            {
                buffer = (buffer << 8) | value;
                bits += 8;
                while (bits >= 5)
                {
                    output.Append(Alphabet[(buffer >> (bits - 5)) & 0x1f]);
                    bits -= 5;
                }
            }

            if (bits > 0)
            {
                output.Append(Alphabet[(buffer << (5 - bits)) & 0x1f]);
            }

            return output.ToString();
        }

        public static byte[] Decode(string value)
        {
            var cleaned = value.Trim().TrimEnd('=').Replace(" ", string.Empty, StringComparison.Ordinal);
            var output = new List<byte>(cleaned.Length * 5 / 8);
            var buffer = 0;
            var bits = 0;

            foreach (var character in cleaned.ToUpperInvariant())
            {
                var index = Alphabet.IndexOf(character, StringComparison.Ordinal);
                if (index < 0)
                {
                    throw new FormatException($"'{character}' is not a base32 character.");
                }

                buffer = (buffer << 5) | index;
                bits += 5;
                if (bits >= 8)
                {
                    output.Add((byte)((buffer >> (bits - 8)) & 0xff));
                    bits -= 8;
                }
            }

            return output.ToArray();
        }
    }
}
