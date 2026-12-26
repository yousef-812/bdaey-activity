using System.Security.Cryptography;
using System.Text;

namespace Bdaey.Api.Platform;

/// <summary>
/// The key the TOTP secrets are encrypted with.
///
/// BDAEY_SECRETS_KEY is empty in .env.example. In Development an empty value falls back
/// to <see cref="DevelopmentDefault"/>; outside Development an empty value, a value
/// shorter than <see cref="MinimumKeyBytes"/> bytes, or the published development
/// default stops the application at startup. A guessable key here would decrypt every
/// second factor in the database.
/// </summary>
public sealed class SecretsKey
{
    public const string ConfigurationName = "BDAEY_SECRETS_KEY";

    public const string DevelopmentDefault = "bdaey-development-secrets-key-not-a-secret";

    public const int MinimumKeyBytes = 32;

    private SecretsKey(byte[] key, bool usedDevelopmentDefault)
    {
        Key = key;
        UsedDevelopmentDefault = usedDevelopmentDefault;
    }

    public byte[] Key { get; }

    public bool UsedDevelopmentDefault { get; }

    public static SecretsKey Resolve(IConfiguration configuration, IHostEnvironment environment) =>
        Resolve(configuration, environment.IsDevelopment());

    /// <summary>
    /// The same rules, without needing a host: the tests use it, and the application
    /// goes through the overload above.
    /// </summary>
    public static SecretsKey Resolve(IConfiguration configuration, bool isDevelopment)
    {
        var configured = configuration[ConfigurationName];

        if (!string.IsNullOrWhiteSpace(configured))
        {
            var bytes = Encoding.UTF8.GetByteCount(configured);
            if (bytes < MinimumKeyBytes)
            {
                throw new InvalidOperationException(
                    $"{ConfigurationName} is {bytes} bytes of key material; at least {MinimumKeyBytes} " +
                    "are required. Generate one with: openssl rand -base64 48");
            }

            if (!isDevelopment &&
                string.Equals(configured, DevelopmentDefault, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"{ConfigurationName} is the published development default, which is not a secret.");
            }

            return new SecretsKey(SHA256.HashData(Encoding.UTF8.GetBytes(configured)), usedDevelopmentDefault: false);
        }

        if (isDevelopment)
        {
            return new SecretsKey(
                SHA256.HashData(Encoding.UTF8.GetBytes(DevelopmentDefault)), usedDevelopmentDefault: true);
        }

        throw new InvalidOperationException(
            $"{ConfigurationName} is not set. It is required outside Development: every TOTP secret is " +
            "encrypted with it, and a published default would decrypt all of them.");
    }
}

/// <summary>
/// AES-GCM for the TOTP secrets. The stored value is nonce (12) || tag (16) ||
/// ciphertext, so a row is self-contained and a re-encryption never needs a second
/// column.
/// </summary>
public sealed class SecretBox
{
    private const int NonceSize = 12;

    private const int TagSize = 16;

    private readonly byte[] _key;

    public SecretBox(SecretsKey key) => _key = key.Key;

    public byte[] Seal(string plaintext)
    {
        var plain = Encoding.UTF8.GetBytes(plaintext);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var cipher = new byte[plain.Length];
        var tag = new byte[TagSize];

        using var aes = new AesGcm(_key, TagSize);
        aes.Encrypt(nonce, plain, cipher, tag);

        var result = new byte[NonceSize + TagSize + cipher.Length];
        nonce.CopyTo(result, 0);
        tag.CopyTo(result, NonceSize);
        cipher.CopyTo(result, NonceSize + TagSize);
        return result;
    }

    public string Open(byte[] sealedValue)
    {
        if (sealedValue.Length < NonceSize + TagSize)
        {
            throw new CryptographicException("The stored secret is too short to be a sealed value.");
        }

        var nonce = sealedValue.AsSpan(0, NonceSize);
        var tag = sealedValue.AsSpan(NonceSize, TagSize);
        var cipher = sealedValue.AsSpan(NonceSize + TagSize);
        var plain = new byte[cipher.Length];

        using var aes = new AesGcm(_key, TagSize);
        aes.Decrypt(nonce, cipher, tag, plain);
        return Encoding.UTF8.GetString(plain);
    }
}
