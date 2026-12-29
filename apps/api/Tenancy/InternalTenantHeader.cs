using System.Security.Cryptography;
using System.Text;

namespace Bdaey.Api.Tenancy;

/// <summary>
/// The tenant host a server-side renderer sends on the API's behalf.
///
/// The storefront renders on the server, and the fetch it uses will not send a Host header:
/// the value is dropped before the request leaves the process. The tenant therefore has to
/// travel in a header of its own — and that header must not be something a browser can set,
/// or "the Host header is the tenant" would be for sale.
///
/// So it is honoured only alongside a shared secret the API and the web process both hold,
/// compared in constant time. No secret configured, no header presented, or a wrong value:
/// both headers are ignored completely and the request is resolved from Host exactly as it
/// was before, so the worst case is the 404 that already happens today.
/// </summary>
public static class InternalTenantHeader
{
    public const string HostName = "X-Bdaey-Tenant-Host";

    public const string SecretName = "X-Bdaey-Internal";

    public const string ConfigurationName = "BDAEY_INTERNAL_TOKEN";

    /// <summary>Development default. Not a secret, and refused outside Development.</summary>
    public const string DevelopmentDefault = "bdaey-development-internal-token-not-a-secret";

    public const int MinimumTokenBytes = 32;

    /// <summary>
    /// The token this process trusts. Null is impossible outside Development: a deployment
    /// without it could not serve a single shop, so it stops at startup instead.
    /// </summary>
    public static string ResolveToken(IConfiguration configuration, bool isDevelopment)
    {
        var configured = configuration[ConfigurationName];

        if (string.IsNullOrWhiteSpace(configured))
        {
            if (isDevelopment)
            {
                return DevelopmentDefault;
            }

            throw new InvalidOperationException(
                $"{ConfigurationName} is not set. The web process and the API must hold the same " +
                "value, or every shop renders as unavailable. Generate one with: openssl rand -base64 48");
        }

        var bytes = Encoding.UTF8.GetByteCount(configured);
        if (bytes < MinimumTokenBytes)
        {
            throw new InvalidOperationException(
                $"{ConfigurationName} is {bytes} bytes of token material; at least {MinimumTokenBytes} " +
                "are required. Generate one with: openssl rand -base64 48");
        }

        if (!isDevelopment && string.Equals(configured, DevelopmentDefault, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"{ConfigurationName} is the published development default, which is not a secret.");
        }

        return configured;
    }

    /// <summary>
    /// The tenant host the caller claims, or null when the claim is not trusted. Null means
    /// "resolve from Host", which is what every request did before this existed.
    /// </summary>
    public static string? TrustedHost(HttpRequest request, string? expectedToken)
    {
        if (string.IsNullOrEmpty(expectedToken))
        {
            return null;
        }

        var presented = request.Headers[SecretName].ToString();
        if (presented.Length == 0)
        {
            return null;
        }

        // Constant time: a token that can be guessed a byte at a time is not a secret.
        if (!CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(presented), Encoding.UTF8.GetBytes(expectedToken)))
        {
            return null;
        }

        var claimed = request.Headers[HostName].ToString().Trim().ToLowerInvariant();

        // A host and nothing else: no port, no path, no user info. Anything else is not a
        // host name this API is willing to resolve.
        if (claimed.Length == 0 || claimed.Contains('/', StringComparison.Ordinal) ||
            claimed.Contains(' ', StringComparison.Ordinal) || claimed.Contains('@', StringComparison.Ordinal))
        {
            return null;
        }

        var colon = claimed.IndexOf(':', StringComparison.Ordinal);
        if (colon >= 0)
        {
            claimed = claimed[..colon];
        }

        return claimed.Length == 0 ? null : claimed;
    }
}
