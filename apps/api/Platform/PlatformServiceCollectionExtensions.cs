using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Bdaey.Api.Platform;

/// <summary>
/// Wiring for the platform administration: the platform host, its own authentication
/// scheme, its own authorization policies and the database scope it writes in.
/// </summary>
public static class PlatformServiceCollectionExtensions
{
    public static IServiceCollection AddBdaeyPlatform(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        // Resolved once, at startup: outside Development a missing host stops the
        // application here rather than serving the platform somewhere nobody chose.
        var settings = new PlatformHostSettings(PlatformHost.Resolve(configuration, environment));
        services.AddSingleton(settings);
        services.AddSingleton(SecretsKey.Resolve(configuration, environment));
        services.AddSingleton<SecretBox>();
        services.AddSingleton<IPasswordHasher<PlatformAdmin>>(_ => new PasswordHasher<PlatformAdmin>());

        services.AddScoped<PlatformRequestSession>();
        services.AddScoped<PlatformDb>();
        services.AddScoped<PlatformStore>();
        services.AddScoped<PlatformTenantStore>();

        services.TryAddSingleton<IHttpContextAccessor, HttpContextAccessor>();
        services.AddSingleton<IAuthorizationHandler, PlatformMfaAuthorizationHandler>();

        // The application's default and fallback policies. They require a session, and
        // on the platform host they require the second factor as well, so a platform
        // endpoint that names no policy is still protected: the pre-MFA endpoints are
        // the ones that name a policy to opt out, not the other way round.
        services.AddAuthorizationBuilder()
            .SetDefaultPolicy(new AuthorizationPolicyBuilder()
                .AddAuthenticationSchemes(PlatformAuthenticationDefaults.HostPolicyScheme)
                .RequireAuthenticatedUser()
                .AddRequirements(new PlatformMfaRequirement())
                .Build())
            .SetFallbackPolicy(new AuthorizationPolicyBuilder()
                .AddAuthenticationSchemes(PlatformAuthenticationDefaults.HostPolicyScheme)
                .RequireAuthenticatedUser()
                .AddRequirements(new PlatformMfaRequirement())
                .Build())
            .AddPolicy(PlatformPolicies.Mfa, policy => policy
                .AddAuthenticationSchemes(PlatformAuthenticationDefaults.HostPolicyScheme)
                .RequireAuthenticatedUser()
                .AddRequirements(new PlatformMfaRequirement()))
            .AddPolicy(PlatformPolicies.Authenticated, policy => policy
                .AddAuthenticationSchemes(PlatformAuthenticationDefaults.Scheme)
                .RequireAuthenticatedUser());

        services.AddBdaeyHostAuthentication();

        return services;
    }

    /// <summary>
    /// Authentication for both kinds of request. The scheme every policy names is a
    /// policy scheme that picks the tenant or the platform handler by host, before
    /// anything is authenticated, so neither cookie is ever read on the other host.
    /// </summary>
    public static IServiceCollection AddBdaeyHostAuthentication(this IServiceCollection services)
    {
        services.AddAuthentication(PlatformAuthenticationDefaults.HostPolicyScheme)
            .AddScheme<AuthenticationSchemeOptions, Identity.SessionAuthenticationHandler>(
                Identity.SessionAuthenticationDefaults.Scheme,
                _ => { })
            .AddScheme<AuthenticationSchemeOptions, PlatformAuthenticationHandler>(
                PlatformAuthenticationDefaults.Scheme,
                _ => { })
            .AddPolicyScheme(PlatformAuthenticationDefaults.HostPolicyScheme, null, options =>
            {
                options.ForwardDefaultSelector = context =>
                {
                    var settings = context.RequestServices.GetRequiredService<PlatformHostSettings>();
                    return PlatformHost.IsPlatformRequest(context, settings.Host)
                        ? PlatformAuthenticationDefaults.Scheme
                        : Identity.SessionAuthenticationDefaults.Scheme;
                };
            });

        return services;
    }
}
