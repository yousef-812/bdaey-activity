using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Json;
using Bdaey.Api.Tenancy;
using Microsoft.AspNetCore.Identity;

namespace Bdaey.Api.Identity;

/// <summary>
/// The authentication endpoints: login, logout and me. Login and me both return the
/// CSRF token the client has to send back in X-CSRF-Token on every state-changing
/// request, because the token is derived from the session and nothing else.
/// </summary>
public static class IdentityEndpoints
{
    /// <summary>Full path of the login endpoint, which is exempt from the CSRF check.</summary>
    public const string LoginPath = "/api/auth/login";

    /// <summary>Full paths of the endpoints the password-change gate lets through.</summary>
    public const string MePath = "/api/auth/me";

    public const string PasswordPath = "/api/auth/password";

    public const string LogoutPath = "/api/auth/logout";

    /// <summary>Consumes a reset link. Anonymous by design: the token is the credential.</summary>
    public const string ResetPath = "/api/auth/reset";

    public const string SessionsPath = "/api/auth/sessions";

    /// <summary>Ten attempts per fifteen minutes per client address.</summary>
    public const string ResetRateLimitPolicy = "reset";

    /// <summary>Name of the fixed-window policy applied to login only.</summary>
    /// <summary>Five wrong current passwords per quarter hour, per account.</summary>
    public const string PasswordChangeRateLimitPolicy = "password-change";

    public const string LoginRateLimitPolicy = "login";

    /// <summary>Same floor as the admin endpoints: a new password is not a guessable one.</summary>
    private const int MinPasswordLength = PasswordPolicy.MinLength;

    /// <summary>
    /// Long enough for a passphrase, short enough that the body stays inside the same limit
    /// login enforces. A password longer than this is refused here rather than stored and
    /// then rejected by the login body limit, which would lock the person out.
    /// </summary>
    public const int MaxPasswordLength = 128;

    /// <summary>A login body is two short strings; anything larger is not a login.</summary>
    private const int MaxLoginBodyBytes = 4096;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static IEndpointRouteBuilder MapIdentityEndpoints(this IEndpointRouteBuilder endpoints)
    {
        // Anonymous by design: there is no session yet. The rate limiter is attached to
        // the endpoint, and the pipeline runs it before the tenant and before any user
        // lookup, so a flood never reaches the database.
        endpoints.MapPost(LoginPath, LoginAsync)
            .AllowAnonymous()
            .RequireRateLimiting(LoginRateLimitPolicy);

        var group = endpoints.MapGroup("/api/auth");

        // Both need a session; the fallback policy is what enforces that.
        group.MapPost("/logout", LogoutAsync);
        group.MapGet("/me", Me);

        // A user changing their own password. Allowed even while must_change_password is
        // set: it is the way out of that state.
        // A stolen session must not be able to guess the current password: the attempts are
        // limited per account, not per address, because the attacker already holds a session.
        group.MapPost("/password", ChangePasswordAsync)
            .RequireRateLimiting(PasswordChangeRateLimitPolicy);

        // The account's own sessions: see them, end one, end all the others.
        group.MapGet("/sessions", ListSessionsAsync);
        group.MapDelete("/sessions/{id:guid}", RevokeSessionAsync);
        group.MapDelete("/sessions", RevokeOtherSessionsAsync);

        // Consuming a reset link: anonymous, because whoever holds the token has no
        // session by definition. It is rate limited per address, and every failure is the
        // same answer.
        endpoints.MapPost(ResetPath, ResetAsync)
            .AllowAnonymous()
            .RequireRateLimiting(ResetRateLimitPolicy);

        return endpoints;
    }

    private static async Task<IResult> LoginAsync(
        HttpContext context,
        IdentityStore store,
        TenantSession tenantSession,
        IPasswordHasher<User> hasher,
        CsrfKey csrfKey,
        CancellationToken cancellationToken)
    {
        // A JSON body only: a cross-site HTML form cannot produce this content type,
        // so the simplest form of login CSRF never reaches the credentials.
        if (!IsJsonContentType(context.Request.ContentType))
        {
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        }

        // Origin, when the client sends one, has to be this very host.
        if (!RequestOrigin.Matches(context.Request))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        var credentials = await ReadCredentialsAsync(context.Request, cancellationToken);
        if (credentials is null)
        {
            return Results.BadRequest(new { error = "email and password are required" });
        }

        var email = credentials.Value.Email.Trim().ToLowerInvariant();

        // Reserve the attempt before hashing anything: the row lock is what makes
        // parallel guesses serialise, and null means "no attempt allowed" (unknown
        // email, inactive user, locked account).
        var attempt = await store.ReserveLoginAttemptAsync(email, cancellationToken);
        if (attempt is null)
        {
            // One hash, so a locked or unknown account takes as long as a wrong password.
            PasswordHashing.SpendVerificationTime(hasher, credentials.Value.Password);
            return InvalidCredentials();
        }

        var user = new User
        {
            Id = attempt.UserId,
            Email = email,
            PasswordHash = attempt.PasswordHash,
            Role = attempt.Role,
        };

        var verification = hasher.VerifyHashedPassword(user, attempt.PasswordHash, credentials.Value.Password);
        if (verification == PasswordVerificationResult.Failed)
        {
            // The reservation has already counted this failure, and locked the account
            // on the fifth consecutive one. That write has to survive the 401, so this
            // request opts in to committing a client error.
            tenantSession.CommitOnClientError = true;
            return InvalidCredentials();
        }

        if (verification == PasswordVerificationResult.SuccessRehashNeeded)
        {
            // The stored hash predates the current parameters. The plaintext is in hand
            // exactly once, so this is the only moment it can be upgraded.
            await store.UpdatePasswordHashAsync(
                attempt.UserId,
                hasher.HashPassword(user, credentials.Value.Password),
                cancellationToken);
        }

        await store.RecordSuccessfulLoginAsync(attempt.UserId, cancellationToken);

        // A session that was already in this browser is revoked, not left alive: a
        // re-login or a switch of user on a shared device must not keep the previous
        // session usable. Login is exempt from the CSRF check for exactly this case.
        var previousToken = context.Request.Cookies[SessionCookie.Name];
        if (!string.IsNullOrEmpty(previousToken))
        {
            await store.DeleteSessionAsync(SessionToken.Hash(previousToken), cancellationToken);
        }

        // Bounded cleanup of this user's own expired rows, so the table cannot grow
        // without limit on an account that logs in often.
        await store.DeleteExpiredSessionsAsync(attempt.UserId, cancellationToken);

        var sessionToken = SessionToken.Create();
        await store.InsertSessionAsync(
            attempt.UserId,
            SessionToken.Hash(sessionToken),
            IdentityStore.SessionLifetime,
            context.Connection.RemoteIpAddress,
            context.Request.Headers.UserAgent.ToString(),
            cancellationToken);

        context.Response.Cookies.Append(SessionCookie.Name, sessionToken, SessionCookie.Options());

        return Results.Ok(new
        {
            user = new { id = attempt.UserId, email, role = attempt.Role },
            csrfToken = CsrfTokens.Compute(csrfKey.Key, sessionToken),
        });
    }

    private static async Task<IResult> LogoutAsync(
        HttpContext context,
        IdentityStore store,
        CancellationToken cancellationToken)
    {
        var sessionToken = context.Request.Cookies[SessionCookie.Name];
        if (!string.IsNullOrEmpty(sessionToken))
        {
            // Deleting the row is what ends the session: the cookie alone is worthless.
            await store.DeleteSessionAsync(SessionToken.Hash(sessionToken), cancellationToken);
        }

        // Same attributes the cookie was set with, Path=/ included: a deletion that
        // dropped any of them would not match the stored cookie.
        context.Response.Cookies.Delete(SessionCookie.Name, SessionCookie.DeletionOptions());
        return Results.NoContent();
    }

    private static IResult Me(HttpContext context, CsrfKey csrfKey)
    {
        var sessionToken = context.Request.Cookies[SessionCookie.Name];
        var principal = context.User;

        if (string.IsNullOrEmpty(sessionToken) || principal.Identity?.IsAuthenticated is not true)
        {
            // Unreachable through the pipeline (authorization requires the session),
            // but fail closed rather than answer with an empty user.
            return Results.Unauthorized();
        }

        var role = principal.FindFirstValue(ClaimTypes.Role);

        return Results.Ok(new
        {
            user = new
            {
                id = Guid.Parse(principal.FindFirstValue(ClaimTypes.NameIdentifier)!),
                email = principal.FindFirstValue(ClaimTypes.Email),
                displayName = principal.FindFirstValue(ClaimTypes.Name),
                role,
                mustChangePassword = principal.FindFirstValue(IdentityClaims.MustChangePassword) == "true",
                // Derived from the role on every request, so a client never has to guess
                // what a role means and a role change shows up here immediately.
                permissions = RolePermissions.For(role),
            },
            // Derived from the session, so it is the same token login returned: the
            // client refreshes it here instead of holding it across reloads.
            csrfToken = CsrfTokens.Compute(csrfKey.Key, sessionToken),
        });
    }

    /// <summary>
    /// The user changing their own password. A successful change clears
    /// must_change_password, so the same session can use the rest of the API from its next
    /// request on; the change and its audit row commit together.
    /// </summary>
    private static async Task<IResult> ChangePasswordAsync(
        HttpContext context,
        UserAdminStore store,
        ChangePasswordRequest request,
        CancellationToken cancellationToken)
    {
        var email = context.User.FindFirstValue(ClaimTypes.Email) ?? string.Empty;
        if (PasswordPolicy.Check(request.NewPassword, email) is { } problem)
        {
            return Results.BadRequest(new { error = problem });
        }

        if (request.NewPassword.Length > MaxPasswordLength)
        {
            return Results.BadRequest(new { error = $"the new password must be at most {MaxPasswordLength} characters" });
        }

        if (request.CurrentPassword is not null && string.Equals(request.NewPassword, request.CurrentPassword, StringComparison.Ordinal))
        {
            // The same password again would clear must_change_password while leaving the
            // temporary password an admin knows still working.
            return Results.BadRequest(new { error = "the new password must be different from the current one" });
        }

        if (string.IsNullOrEmpty(request.CurrentPassword))
        {
            return Results.BadRequest(new { error = "the current password is required" });
        }

        var userId = Guid.Parse(context.User.FindFirstValue(ClaimTypes.NameIdentifier)!);

        // The session doing the change is the one that survives it.
        var currentToken = context.Request.Cookies[SessionCookie.Name];
        var result = await store.ChangeOwnPasswordAsync(
            userId, request.CurrentPassword, request.NewPassword, currentToken, cancellationToken);

        return result.Outcome switch
        {
            UserWriteOutcome.Ok => Results.NoContent(),
            UserWriteOutcome.NotFound => Results.NotFound(),
            _ => Results.BadRequest(new { error = result.Message }),
        };
    }

    /// <summary>
    /// Consumes a reset token and sets the new password. The response never says why a
    /// token was refused: unknown, expired, already used, superseded and another tenant's
    /// token are one answer, so the endpoint cannot be used to test guesses.
    /// </summary>
    private static async Task<IResult> ResetAsync(
        HttpContext context,
        RecoveryStore store,
        ResetRequest request,
        CancellationToken cancellationToken)
    {
        // The route is used from a mail client by someone who may already be signed in, so
        // it cannot require a CSRF token. It carries the checks login carries instead: a
        // JSON body only, and an Origin, when one is sent, that is this very host.
        if (!IsJsonContentType(context.Request.ContentType))
        {
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        }

        if (!RequestOrigin.Matches(context.Request))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        if (string.IsNullOrWhiteSpace(request.Token))
        {
            return InvalidToken();
        }

        var result = await store.ConsumeResetTokenAsync(request.Token, request.NewPassword, cancellationToken);

        return result.Outcome switch
        {
            // No session is created: the person signs in with the new password.
            ResetOutcome.Ok => Results.NoContent(),
            ResetOutcome.WeakPassword => Results.BadRequest(new { error = result.Message }),
            _ => InvalidToken(),
        };
    }

    private static IResult InvalidToken() =>
        Results.BadRequest(new { error = "invalid_or_expired_token" });

    /// <summary>The caller's own sessions, with the one making this request marked.</summary>
    private static async Task<IResult> ListSessionsAsync(
        HttpContext context, RecoveryStore store, CancellationToken cancellationToken)
    {
        var userId = Guid.Parse(context.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var current = context.Request.Cookies[SessionCookie.Name];

        var sessions = await store.ListSessionsAsync(
            userId, string.IsNullOrEmpty(current) ? null : SessionToken.Hash(current), cancellationToken);

        return Results.Ok(sessions);
    }

    private static async Task<IResult> RevokeSessionAsync(
        Guid id, HttpContext context, RecoveryStore store, CancellationToken cancellationToken)
    {
        var userId = Guid.Parse(context.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        return await store.RevokeSessionAsync(userId, id, cancellationToken)
            ? Results.NoContent()
            : Results.NotFound();
    }

    /// <summary>Ends every session except this one, which is the "I lost a device" button.</summary>
    private static async Task<IResult> RevokeOtherSessionsAsync(
        HttpContext context, RecoveryStore store, CancellationToken cancellationToken)
    {
        var userId = Guid.Parse(context.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var current = context.Request.Cookies[SessionCookie.Name];

        var revoked = await store.RevokeOtherSessionsAsync(
            userId, string.IsNullOrEmpty(current) ? null : SessionToken.Hash(current), cancellationToken);

        return Results.Ok(new { revoked });
    }

    /// <summary>
    /// The one body every credential failure returns: unknown email, wrong password,
    /// inactive user and locked account are byte-identical, so the response cannot be
    /// used to tell them apart.
    /// </summary>
    private static IResult InvalidCredentials() =>
        Results.Json(
            new { error = "invalid_credentials" },
            statusCode: StatusCodes.Status401Unauthorized);

    /// <summary>
    /// Reads at most <see cref="MaxLoginBodyBytes"/> of body, whatever the request
    /// claims its length is: Content-Length can be absent (a chunked request) or a lie,
    /// so the cap is enforced while reading, not from the header.
    /// </summary>
    private static async Task<(string Email, string Password)?> ReadCredentialsAsync(
        HttpRequest request,
        CancellationToken cancellationToken)
    {
        if (request.ContentLength > MaxLoginBodyBytes)
        {
            return null;
        }

        using var body = new MemoryStream();
        var chunk = new byte[1024];
        int read;
        while ((read = await request.Body.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (body.Length + read > MaxLoginBodyBytes)
            {
                // Same answer as a declared oversized body: the request is not a login.
                return null;
            }

            body.Write(chunk, 0, read);
        }

        body.Position = 0;

        try
        {
            var credentials = await JsonSerializer.DeserializeAsync<LoginRequest>(
                body, JsonOptions, cancellationToken);

            if (credentials is null ||
                string.IsNullOrWhiteSpace(credentials.Email) ||
                string.IsNullOrEmpty(credentials.Password))
            {
                return null;
            }

            return (credentials.Email, credentials.Password);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool IsJsonContentType(string? contentType) =>
        MediaTypeHeaderValue.TryParse(contentType, out var parsed) &&
        string.Equals(parsed.MediaType, "application/json", StringComparison.OrdinalIgnoreCase);

    private sealed record LoginRequest(string Email, string Password);

    private sealed record ChangePasswordRequest(string? CurrentPassword, string? NewPassword);

    private sealed record ResetRequest(string? Token, string? NewPassword);
}
