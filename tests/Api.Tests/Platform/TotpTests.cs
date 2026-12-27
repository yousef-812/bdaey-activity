using Bdaey.Api.Platform;
using Xunit;

namespace Bdaey.Api.Tests.Platform;

/// <summary>
/// The TOTP implementation against the published RFC vectors, and the small pieces
/// around it that are easy to get subtly wrong: the base32 alphabet, the window and the
/// six-digit formatting.
/// </summary>
public sealed class TotpTests
{
    /// <summary>RFC 6238 Appendix B: the ASCII secret "12345678901234567890".</summary>
    private const string RfcSecret = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ";

    [Theory]
    [InlineData(59, "94287082")]
    [InlineData(1111111109, "07081804")]
    [InlineData(1111111111, "14050471")]
    [InlineData(1234567890, "89005924")]
    [InlineData(2000000000, "69279037")]
    [InlineData(20000000000, "65353130")]
    public void The_Rfc_6238_Vectors_Match(long unixSeconds, string expected)
    {
        var step = unixSeconds / Totp.StepSeconds;
        Assert.Equal(expected, Totp.Compute(RfcSecret, step, digits: 8));
    }

    [Fact]
    public void A_Six_Digit_Code_Is_The_Last_Six_Digits_Of_The_Eight_Digit_One()
    {
        var step = 59 / Totp.StepSeconds;
        var eight = Totp.Compute(RfcSecret, step, digits: 8);
        Assert.Equal(eight[^6..], Totp.Compute(RfcSecret, step));
    }

    [Fact]
    public void Base32_Round_Trips_And_Rejects_Foreign_Characters()
    {
        var bytes = new byte[] { 0x00, 0x01, 0x02, 0xfe, 0xff, 0x7f };
        Assert.Equal(bytes, Totp.Base32.Decode(Totp.Base32.Encode(bytes)));
        Assert.Throws<FormatException>(() => Totp.Base32.Decode("not-base32!"));
    }

    [Fact]
    public void Verification_Accepts_One_Step_Either_Side_And_Reports_The_Step()
    {
        var secret = Totp.CreateSecret();
        var now = DateTimeOffset.UnixEpoch.AddSeconds(1_800_000_000);
        var current = Totp.StepAt(now);

        Assert.True(Totp.TryVerify(secret, Totp.Compute(secret, current), now, out var exact));
        Assert.Equal(current, exact);

        Assert.True(Totp.TryVerify(secret, Totp.Compute(secret, current - 1), now, out var behind));
        Assert.Equal(current - 1, behind);

        Assert.True(Totp.TryVerify(secret, Totp.Compute(secret, current + 1), now, out var ahead));
        Assert.Equal(current + 1, ahead);

        // Two steps out is outside the window.
        Assert.False(Totp.TryVerify(secret, Totp.Compute(secret, current + 2), now, out _));
        Assert.False(Totp.TryVerify(secret, "000000", now, out _));
        Assert.False(Totp.TryVerify(secret, "12345", now, out _));
        Assert.False(Totp.TryVerify(secret, "abcdef", now, out _));
    }

    [Fact]
    public void A_Secret_Is_Twenty_Bytes_Of_Base32()
    {
        var secret = Totp.CreateSecret();
        Assert.Equal(32, secret.Length);
        Assert.Equal(Totp.SecretBytes, Totp.Base32.Decode(secret).Length);
    }

    [Fact]
    public void The_Sealed_Secret_Round_Trips_And_Refuses_A_Modified_Value()
    {
        var box = new SecretBox(new SecretsKeyFixture().Key);
        var sealedValue = box.Seal("JBSWY3DPEHPK3PXP");
        Assert.Equal("JBSWY3DPEHPK3PXP", box.Open(sealedValue));

        sealedValue[^1] ^= 0xff;
        Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(() => box.Open(sealedValue));
    }

    /// <summary>A key of the right size, built the way the application builds it.</summary>
    private sealed class SecretsKeyFixture
    {
        public SecretsKey Key { get; } = Resolve();

        private static SecretsKey Resolve()
        {
            var configuration = new Microsoft.Extensions.Configuration.ConfigurationManager
            {
                [SecretsKey.ConfigurationName] = "test-secrets-key-with-at-least-32-bytes-of-material",
            };

            return SecretsKey.Resolve(configuration, isDevelopment: true);
        }
    }
}
