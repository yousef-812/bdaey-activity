using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;

namespace Bdaey.Api.Platform;

/// <summary>
/// The second factor, as an authorization requirement.
///
/// It is host aware on purpose: the same requirement is part of the application's
/// default and fallback policies, which every endpoint inherits. On a tenant host it
/// asks for nothing extra, so the tenant API behaves exactly as before. On the platform
/// host it asks for a platform session that has passed the TOTP step, which means an
/// endpoint added later is protected without anyone remembering to add a policy.
///
/// The endpoints that must work before the second factor (login, the TOTP steps and
/// logout) opt out by naming their own policy instead of inheriting the fallback.
/// </summary>
public sealed class PlatformMfaRequirement : IAuthorizationRequirement;

/// <summary>Grants <see cref="PlatformMfaRequirement"/> per host, as described above.</summary>
public sealed class PlatformMfaAuthorizationHandler : AuthorizationHandler<PlatformMfaRequirement>
{
    private readonly IHttpContextAccessor _accessor;
    private readonly PlatformHostSettings _settings;

    public PlatformMfaAuthorizationHandler(IHttpContextAccessor accessor, PlatformHostSettings settings)
    {
        _accessor = accessor;
        _settings = settings;
    }

    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        PlatformMfaRequirement requirement)
    {
        var http = _accessor.HttpContext;
        if (http is null)
        {
            return Task.CompletedTask;
        }

        if (!PlatformHost.IsPlatformRequest(http, _settings.Host))
        {
            // A tenant request: the tenant rules apply, and they are enforced by the
            // tenant policies and PasswordChangeGateMiddleware.
            context.Succeed(requirement);
            return Task.CompletedTask;
        }

        if (http.User.Identity is { IsAuthenticated: true } identity &&
            string.Equals(identity.AuthenticationType, PlatformAuthenticationDefaults.Scheme, StringComparison.Ordinal) &&
            string.Equals(
                http.User.FindFirst(PlatformClaims.MfaPassed)?.Value, "true", StringComparison.Ordinal))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}

/// <summary>The platform policies, named in one place.</summary>
public static class PlatformPolicies
{
    /// <summary>A platform session, second factor included. What the platform group uses.</summary>
    public const string Mfa = "platform-mfa";

    /// <summary>
    /// A platform session before the second factor: only the login follow-ups use it,
    /// and it is the one policy that deliberately does not require mfa_passed.
    /// </summary>
    public const string Authenticated = "platform-authenticated";
}
