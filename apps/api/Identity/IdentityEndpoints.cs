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
    /// <summary>Name of the fixed-window policy applied to login only.</summary>
    public const string LoginRateLimitPolicy = "login";

    /// <summary>A login body is two short strings; anything larger is not a login.</summary>
    private const int MaxLoginBodyBytes = 4096;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static IEndpointRouteBuilder MapIdentityEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/auth");

        // Anonymous by design: there is no session yet. The rate limiter is attached to
        // the endpoint, and the pipeline runs it before the tenant and before any user
        // lookup, so a flood never reaches the database.
        group.MapPost("/login", LoginAsync)
            .AllowAnonymous()
            .RequireRateLimiting(LoginRateLimitPolicy);

        // Both need a session; the fallback policy is what enforces that.
        group.MapPost("/logout", LogoutAsync);
        group.MapGet("/me", Me);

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

        var sessionToken = SessionToken.Create();
        await store.InsertSessionAsync(
            attempt.UserId,
            SessionToken.Hash(sessionToken),
            IdentityStore.SessionLifetime,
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

        return Results.Ok(new
        {
            user = new
            {
                id = Guid.Parse(principal.FindFirstValue(ClaimTypes.NameIdentifier)!),
                email = principal.FindFirstValue(ClaimTypes.Email),
                role = principal.FindFirstValue(ClaimTypes.Role),
            },
            // Derived from the session, so it is the same token login returned: the
            // client refreshes it here instead of holding it across reloads.
            csrfToken = CsrfTokens.Compute(csrfKey.Key, sessionToken),
        });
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

    private static async Task<(string Email, string Password)?> ReadCredentialsAsync(
        HttpRequest request,
        CancellationToken cancellationToken)
    {
        if (request.ContentLength > MaxLoginBodyBytes)
        {
            return null;
        }

        try
        {
            var credentials = await JsonSerializer.DeserializeAsync<LoginRequest>(
                request.Body, JsonOptions, cancellationToken);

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
}
