using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;

namespace Bdaey.Api.Identity;

/// <summary>
/// Wiring for the Identity module: the password hasher, session authentication, the
/// deny-by-default authorization policy, the login rate limiter and the forwarded
/// header rules that limiter depends on.
/// </summary>
public static class IdentityServiceCollectionExtensions
{
    /// <summary>Comma-separated proxy addresses (single IPs or CIDR) that may set X-Forwarded-*.</summary>
    public const string KnownProxiesConfigurationName = "BDAEY_KNOWN_PROXIES";

    private const int LoginPermitLimit = 20;

    private static readonly TimeSpan LoginWindow = TimeSpan.FromMinutes(5);

    public static IServiceCollection AddBdaeyIdentity(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        // The shared framework's hasher: no new package, and the hashes are the
        // ASP.NET Core Identity V3 format.
        services.AddSingleton<IPasswordHasher<User>>(_ => new PasswordHasher<User>());
        services.AddSingleton(CsrfKey.Resolve(configuration, environment));
        services.AddScoped<IdentityStore>();

        services.AddAuthentication(SessionAuthenticationDefaults.Scheme)
            .AddScheme<AuthenticationSchemeOptions, SessionAuthenticationHandler>(
                SessionAuthenticationDefaults.Scheme,
                _ => { });

        // Deny by default: every endpoint requires a session unless it says
        // AllowAnonymous, and that list is short and reviewed in Program.cs.
        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder()
                .AddAuthenticationSchemes(SessionAuthenticationDefaults.Scheme)
                .RequireAuthenticatedUser()
                .Build());

        services.Configure<ForwardedHeadersOptions>(options =>
        {
            // X-Forwarded-For (the client IP the rate limiter partitions on) and
            // X-Forwarded-Proto (the scheme the Origin check compares) only.
            // X-Forwarded-Host is deliberately absent: the Host header picks the
            // tenant, and no header may override it.
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.ForwardLimit = 1;

            // Only the proxies named here are believed. With none named, both lists
            // stay empty and the headers are ignored, so a client cannot choose its
            // own IP or scheme.
            //
            // Staging and production must set BDAEY_KNOWN_PROXIES to the load balancer
            // addresses. Until they do, every request appears to come from the proxy:
            // the login limiter would put all clients in one bucket and the scheme
            // would look like plain http behind a TLS-terminating proxy.
            options.KnownProxies.Clear();
            options.KnownNetworks.Clear();
            foreach (var proxy in ReadProxies(configuration[KnownProxiesConfigurationName]))
            {
                if (proxy.Contains('/', StringComparison.Ordinal))
                {
                    // KnownNetworks still takes the HttpOverrides network type on this
                    // framework version.
                    options.KnownNetworks.Add(Microsoft.AspNetCore.HttpOverrides.IPNetwork.Parse(proxy));
                }
                else
                {
                    options.KnownProxies.Add(IPAddress.Parse(proxy));
                }
            }
        });

        services.AddRateLimiter(options =>
        {
            // An empty body: the limiter says nothing about the account behind the IP.
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            options.AddPolicy(IdentityEndpoints.LoginRateLimitPolicy, httpContext =>
                RateLimitPartition.GetFixedWindowLimiter(
                    // Per host and client IP: one tenant's login traffic cannot exhaust
                    // another's budget, and one address cannot spray across tenants.
                    partitionKey: $"{httpContext.Request.Host.Host}|{httpContext.Connection.RemoteIpAddress}",
                    factory: _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = LoginPermitLimit,
                        Window = LoginWindow,
                        QueueLimit = 0,
                    }));
        });

        return services;
    }

    private static IEnumerable<string> ReadProxies(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? []
            : value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
