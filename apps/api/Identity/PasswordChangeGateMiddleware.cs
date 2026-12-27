namespace Bdaey.Api.Identity;

/// <summary>
/// While an account has must_change_password set, its session may do exactly three
/// things: read who it is, change the password, and log out. Everything else answers 403,
/// so an account created by an admin, or reset by one, cannot be used for anything else
/// until the person behind it has chosen their own password.
///
/// It runs after authentication, because it reads the claim the session lookup set, and
/// before CSRF and authorization, so a blocked request never reaches an endpoint.
/// </summary>
public sealed class PasswordChangeGateMiddleware
{
    private static readonly string[] AllowedPaths =
    [
        // Login is allowed through even while a session is in this state. The session cookie
        // is still in the browser, so the request carries the must-change claim; without this
        // entry a person on a temporary password could not sign in as anybody, including
        // themselves with their new one.
        IdentityEndpoints.LoginPath,
        IdentityEndpoints.ResetPath,
        IdentityEndpoints.MePath,
        IdentityEndpoints.PasswordPath,
        IdentityEndpoints.LogoutPath,
    ];

    private readonly RequestDelegate _next;

    public PasswordChangeGateMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(HttpContext context)
    {
        var mustChange = context.User.Identity?.IsAuthenticated is true &&
                         context.User.FindFirst(IdentityClaims.MustChangePassword)?.Value == "true";

        if (mustChange && !IsAllowed(context.Request.Path))
        {
            // Authenticated but not yet allowed to do anything: 403, not 401.
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        await _next(context);
    }

    private static bool IsAllowed(PathString path) =>
        AllowedPaths.Contains(path.Value ?? string.Empty, StringComparer.OrdinalIgnoreCase);
}
