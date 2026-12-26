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
        services.AddScoped<UserAdminStore>();

        services.AddAuthentication(SessionAuthenticationDefaults.Scheme)
            .AddScheme<AuthenticationSchemeOptions, SessionAuthenticationHandler>(
                SessionAuthenticationDefaults.Scheme,
                _ => { });

        // Deny by default: every endpoint requires a session unless it says
        // AllowAnonymous, and that list is short and reviewed in Program.cs.
        // The permission map is the only source of authority: an endpoint names a
        // permission, the handler asks the fixed role map, and a role nobody granted it
        // gets 403. An account that must change its password is stopped earlier, by
        // PasswordChangeGateMiddleware.
        services.AddSingleton<IAuthorizationHandler, PermissionAuthorizationHandler>();

        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder()
                .AddAuthenticationSchemes(SessionAuthenticationDefaults.Scheme)
                .RequireAuthenticatedUser()
                .Build())
            .AddPolicy(Permissions.UsersRead, policy => policy
                .RequireAuthenticatedUser()
                .AddRequirements(new PermissionRequirement(Permissions.UsersRead)))
            .AddPolicy(Permissions.UsersWrite, policy => policy
                .RequireAuthenticatedUser()
                .AddRequirements(new PermissionRequirement(Permissions.UsersWrite)))
            .AddPolicy(Permissions.AuditRead, policy => policy
                .RequireAuthenticatedUser()
                .AddRequirements(new PermissionRequirement(Permissions.AuditRead)));

        services.Configure<ForwardedHeadersOptions>(options =>
        {
            // X-Forwarded-For (the client IP the rate limiter partitions on) and
            // X-Forwarded-Proto (the scheme the Origin check compares) only.
            // X-Forwarded-Host is deliberately absent: the Host header picks the
            // tenant, and no header may override it.
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.ForwardLimit = 1;

            // Only the proxies named in BDAEY_KNOWN_PROXIES are believed. The
            // middleware itself is only added to the pipeline when that list is not
            // empty (Program.cs), so with no proxy configured these headers are never
            // read at all: a client cannot choose its own IP or scheme.
            options.KnownProxies.Clear();
            options.KnownNetworks.Clear();

            foreach (var proxy in TrustedProxies.Read(configuration))
            {
                try
                {
                    if (proxy.Contains('/', StringComparison.Ordinal))
                    {
                        // KnownNetworks still takes the HttpOverrides network type on
                        // this framework version.
                        options.KnownNetworks.Add(Microsoft.AspNetCore.HttpOverrides.IPNetwork.Parse(proxy));
                    }
                    else
                    {
                        options.KnownProxies.Add(IPAddress.Parse(proxy));
                    }
                }
                catch (Exception exception) when (exception is FormatException or ArgumentException)
                {
                    // Fail at startup rather than silently trusting nobody: a typo in the
                    // proxy list would otherwise show up as every client sharing one
                    // rate-limit bucket.
                    throw new InvalidOperationException(
                        $"{TrustedProxies.ConfigurationName} contains '{proxy}', which is neither an IP " +
                        "address nor a CIDR block.",
                        exception);
                }
            }
        });

        services.AddRateLimiter(options =>
        {
            // An empty body: the limiter says nothing about the account behind the IP.
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            options.AddPolicy(IdentityEndpoints.LoginRateLimitPolicy, httpContext =>
                RateLimitPartition.GetFixedWindowLimiter(
                    // The partition key is the lower-cased request host plus the client
                    // IP address as the connection sees it (the forwarded address only
                    // when a configured proxy set it): one tenant's login traffic cannot
                    // exhaust another's budget, and one address cannot spray across
                    // tenants.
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

}
