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

    /// <summary>Five wrong current passwords per quarter hour, per account.</summary>
    private const int PasswordChangePermitLimit = 5;

    private static readonly TimeSpan PasswordChangeWindow = TimeSpan.FromMinutes(15);

    /// <summary>A short, stable, non-secret stand-in for the session doing the asking.</summary>
    private static string SessionKey(HttpContext context)
    {
        var token = context.Request.Cookies[SessionCookie.Name];
        if (string.IsNullOrEmpty(token))
        {
            return context.Connection.RemoteIpAddress?.ToString() ?? "none";
        }

        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token));
        return Convert.ToHexString(hash)[..16];
    }

    /// <summary>Ten reset attempts per address per fifteen minutes: guessing is hopeless.</summary>
    private const int ResetPermitLimit = 10;

    private static readonly TimeSpan ResetWindow = TimeSpan.FromMinutes(15);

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
        services.AddScoped<RecoveryStore>();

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
                .AddRequirements(new PermissionRequirement(Permissions.AuditRead)))
            .AddPolicy(Permissions.CatalogRead, policy => policy
                .RequireAuthenticatedUser()
                .AddRequirements(new PermissionRequirement(Permissions.CatalogRead)))
            .AddPolicy(Permissions.CatalogManage, policy => policy
                .RequireAuthenticatedUser()
                .AddRequirements(new PermissionRequirement(Permissions.CatalogManage)))
            .AddPolicy(Permissions.CatalogCost, policy => policy
                .RequireAuthenticatedUser()
                .AddRequirements(new PermissionRequirement(Permissions.CatalogCost)))
            .AddPolicy(Permissions.InventoryRead, policy => policy
                .RequireAuthenticatedUser()
                .AddRequirements(new PermissionRequirement(Permissions.InventoryRead)))
            .AddPolicy(Permissions.InventoryManage, policy => policy
                .RequireAuthenticatedUser()
                .AddRequirements(new PermissionRequirement(Permissions.InventoryManage)))
            .AddPolicy(Permissions.InventoryAdjust, policy => policy
                .RequireAuthenticatedUser()
                .AddRequirements(new PermissionRequirement(Permissions.InventoryAdjust)))
            .AddPolicy(Permissions.OrdersRead, policy => policy
                .RequireAuthenticatedUser()
                .AddRequirements(new PermissionRequirement(Permissions.OrdersRead)))
            .AddPolicy(Permissions.OrdersManage, policy => policy
                .RequireAuthenticatedUser()
                .AddRequirements(new PermissionRequirement(Permissions.OrdersManage)))
            .AddPolicy(Permissions.StoreManage, policy => policy
                .RequireAuthenticatedUser()
                .AddRequirements(new PermissionRequirement(Permissions.StoreManage)))
            .AddPolicy(Permissions.AccountRead, policy => policy
                .AddRequirements(new PermissionRequirement(Permissions.AccountRead)));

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

        // The platform's second-factor budget is a setting so a test can raise it: every
        // request in a test server comes from one address, and ten of them is a suite.
        var totpLimit = configuration.GetValue("Platform:TotpRateLimitPer5Minutes", 10);

        // The storefront's guest limit is a setting so a test can raise it: every request in
        // a test server comes from the same address, and ten of them is a whole suite.
        var storeOrderLimit = configuration.GetValue("Storefront:OrderRateLimitPer10Minutes", 10);
        var storeQuoteLimit = configuration.GetValue("Storefront:QuoteRateLimitPer10Minutes", 120);
        var storeTrackLimit = configuration.GetValue("Storefront:TrackRateLimitPer10Minutes", 60);

        // The recovery limit is a setting for the same reason: one address runs a whole class
        // of recovery tests, so the class raises it deliberately. The production figure stays
        // the default, and one test sets a small budget of its own to prove the limiter still
        // answers 429 at the boundary.
        var resetLimit = configuration.GetValue("Identity:ResetRateLimitPer15Minutes", ResetPermitLimit);

        // The public signup routes have no account to partition on, and checking a coupon is
        // the cheapest thing on the internet to guess at. A setting, like the others, so the
        // suite can raise it while production keeps the default.
        var onboardingLimit = configuration.GetValue("Onboarding:PublicRateLimitPer10Minutes", 30);

        services.AddRateLimiter(options =>
        {
            // An empty body: the limiter says nothing about the account behind the IP.
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            // The platform's second factor: a six-digit code with nothing counting the
            // guesses is a code worth guessing, so the routes carry their own budget,
            // partitioned by host and address like login.
            options.AddPolicy(Platform.PlatformEndpoints.TotpRateLimitPolicy, httpContext =>
                RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey: $"totp|{httpContext.Request.Host.Host}|{httpContext.Connection.RemoteIpAddress}",
                    factory: _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = totpLimit,
                        Window = TimeSpan.FromMinutes(5),
                        QueueLimit = 0,
                    }));

            // Changing a password is the one endpoint where the attacker already holds a
            // session: the budget belongs to the session, not to the address, and the host
            // keeps one tenant's accounts from exhausting another's.
            //
            // The partition key is the session cookie rather than the user id because the
            // limiter runs before authentication does: there is no principal yet, and the
            // cookie is the one thing on the request that identifies who is asking. It is
            // hashed so no token sits in a dictionary key.
            options.AddPolicy(IdentityEndpoints.PasswordChangeRateLimitPolicy, httpContext =>
                RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey: $"password|{httpContext.Request.Host.Host}|{SessionKey(httpContext)}",
                    factory: _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = PasswordChangePermitLimit,
                        Window = PasswordChangeWindow,
                        QueueLimit = 0,
                    }));
            options.AddPolicy(IdentityEndpoints.ResetRateLimitPolicy, httpContext =>
                RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey: $"reset|{httpContext.Connection.RemoteIpAddress}",
                    factory: _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = resetLimit,
                        Window = ResetWindow,
                        QueueLimit = 0,
                    }));

            // The storefront's guest writes: ten orders per ten minutes per address, per
            // host. A guest has no account to partition on, so the address is what there is;
            // the host is in the key so one shop's traffic cannot exhaust another's.
            options.AddPolicy(Storefront.StorefrontEndpoints.OrderRateLimitPolicy, httpContext =>
                RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey: $"store|{httpContext.Request.Host.Host}|{httpContext.Connection.RemoteIpAddress}",
                    factory: _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = storeOrderLimit,
                        Window = TimeSpan.FromMinutes(10),
                        QueueLimit = 0,
                    }));

            // A quote is what a cart page calls on every change and tracking is a read a guest
            // may refresh, so neither may share the order budget: one guest changing their
            // mind a few times, or a shared mobile address, would otherwise lock checkout.
            options.AddPolicy(Storefront.StorefrontEndpoints.QuoteRateLimitPolicy, httpContext =>
                RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey: $"quote|{httpContext.Request.Host.Host}|{httpContext.Connection.RemoteIpAddress}",
                    factory: _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = storeQuoteLimit,
                        Window = TimeSpan.FromMinutes(10),
                        QueueLimit = 0,
                    }));

            options.AddPolicy(Storefront.StorefrontEndpoints.TrackRateLimitPolicy, httpContext =>
                RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey: $"track|{httpContext.Request.Host.Host}|{httpContext.Connection.RemoteIpAddress}",
                    factory: _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = storeTrackLimit,
                        Window = TimeSpan.FromMinutes(10),
                        QueueLimit = 0,
                    }));

            // The public signup routes: a code is short enough to guess, and the form is the
            // only thing that should ever call them. Partitioned by host and address, like the
            // storefront's guest writes, because there is no account behind either.
            options.AddPolicy(Onboarding.CouponEndpoints.PublicRateLimitPolicy, httpContext =>
                RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey: $"onboarding|{httpContext.Request.Host.Host}|{httpContext.Connection.RemoteIpAddress}",
                    factory: _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = onboardingLimit,
                        Window = TimeSpan.FromMinutes(10),
                        QueueLimit = 0,
                    }));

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
