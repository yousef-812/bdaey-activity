using System.Security.Cryptography;
using System.Text;

namespace Bdaey.Api.Identity;

/// <summary>
/// The server key the CSRF tokens are derived from. It comes from configuration
/// rather than being generated at startup, so a token stays valid across restarts
/// and across replicas.
///
/// BDAEY_CSRF_KEY is empty in .env.example. In Development and in tests an empty
/// value falls back to <see cref="DevelopmentDefault"/>; outside Development an empty
/// value stops the application at startup, because a published default would make
/// every CSRF token forgeable.
/// </summary>
public sealed class CsrfKey
{
    public const string ConfigurationName = "BDAEY_CSRF_KEY";

    /// <summary>Development default. Not a secret, and refused outside Development.</summary>
    public const string DevelopmentDefault = "bdaey-development-csrf-key-not-a-secret";

    private CsrfKey(byte[] key, bool usedDevelopmentDefault)
    {
        Key = key;
        UsedDevelopmentDefault = usedDevelopmentDefault;
    }

    public byte[] Key { get; }

    /// <summary>True when the development default was used; the startup log says so.</summary>
    public bool UsedDevelopmentDefault { get; }

    public static CsrfKey Resolve(IConfiguration configuration, IHostEnvironment environment)
    {
        var configured = configuration[ConfigurationName];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return new CsrfKey(Derive(configured), usedDevelopmentDefault: false);
        }

        if (environment.IsDevelopment())
        {
            return new CsrfKey(Derive(DevelopmentDefault), usedDevelopmentDefault: true);
        }

        throw new InvalidOperationException(
            $"{ConfigurationName} is not set. It is required outside Development: every CSRF token is " +
            "derived from it, so a published default would let anyone forge one.");
    }

    private static byte[] Derive(string value) => SHA256.HashData(Encoding.UTF8.GetBytes(value));
}
