namespace Bdaey.Api.Identity;

/// <summary>
/// The proxies allowed to set X-Forwarded-For and X-Forwarded-Proto, from
/// BDAEY_KNOWN_PROXIES: a comma-separated list of IP addresses and CIDR blocks.
///
/// When nothing is configured the forwarded headers are not read at all — Program.cs
/// does not even call UseForwardedHeaders — because trusting them from an unconfigured
/// peer would let any client choose its own address (which is what the login rate
/// limiter partitions on) and its own scheme (which the Origin check compares).
///
/// Staging and production must set this to the load balancer addresses; until they do,
/// every request looks like the proxy.
/// </summary>
public static class TrustedProxies
{
    public const string ConfigurationName = "BDAEY_KNOWN_PROXIES";

    /// <summary>True when at least one proxy entry is configured.</summary>
    public static bool IsConfigured(IConfiguration configuration) =>
        !string.IsNullOrWhiteSpace(configuration[ConfigurationName]);

    public static IReadOnlyList<string> Read(IConfiguration configuration) =>
        (configuration[ConfigurationName] ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
