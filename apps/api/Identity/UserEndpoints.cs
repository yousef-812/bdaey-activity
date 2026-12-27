using System.Security.Claims;

namespace Bdaey.Api.Identity;

/// <summary>
/// User administration and the audit trail. Every endpoint sits behind a permission
/// policy, and every write goes through <see cref="UserAdminStore"/>, which puts the
/// change and its audit row in one transaction.
/// </summary>
public static class UserEndpoints
{
    public const string UsersPath = "/api/users";

    public const string AuditPath = "/api/audit";

    private const int DefaultPageSize = 50;

    private const int MaxPageSize = 200;

    private const int MaxDisplayNameLength = 200;

    private const int MaxEmailLength = 254;

    public static IEndpointRouteBuilder MapUserEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var users = endpoints.MapGroup(UsersPath);

        users.MapGet(string.Empty, ListUsersAsync)
            .RequireAuthorization(Permissions.UsersRead);

        users.MapPost(string.Empty, CreateUserAsync)
            .RequireAuthorization(Permissions.UsersWrite);

        users.MapPatch("/{id:guid}", UpdateUserAsync)
            .RequireAuthorization(Permissions.UsersWrite);

        users.MapPost("/{id:guid}/password", ResetPasswordAsync)
            .RequireAuthorization(Permissions.UsersWrite);

        // The owner clearing a lockout: the person cannot do it themselves, and waiting
        // out fifteen minutes is not always an option.
        users.MapPost("/{id:guid}/unlock", UnlockAsync)
            .RequireAuthorization(Permissions.UsersWrite);

        endpoints.MapGet(AuditPath, ListAuditAsync)
            .RequireAuthorization(Permissions.AuditRead);

        return endpoints;
    }

    private static async Task<IResult> ListUsersAsync(
        UserAdminStore store,
        int? limit,
        int? offset,
        CancellationToken cancellationToken)
    {
        var users = await store.ListUsersAsync(PageSize(limit), Skip(offset), cancellationToken);
        return Results.Ok(users);
    }

    private static async Task<IResult> CreateUserAsync(
        HttpContext context,
        UserAdminStore store,
        CreateUserRequest request,
        CancellationToken cancellationToken)
    {
        var email = NormalizeEmail(request.Email);
        if (email is null)
        {
            return Results.BadRequest(new { error = "a valid email is required" });
        }

        if (!Roles.IsValid(request.Role))
        {
            return Results.BadRequest(new { error = $"role must be one of: {string.Join(", ", Roles.All)}" });
        }

        if (PasswordPolicy.Check(request.Password, email) is { } problem)
        {
            return Results.BadRequest(new { error = problem });
        }

        if (request.Password.Length > IdentityEndpoints.MaxPasswordLength)
        {
            // The same ceiling login applies to a body: a password longer than this would be
            // stored and then refused at the login endpoint, which locks the person out.
            return Results.BadRequest(
                new { error = $"password must be at most {IdentityEndpoints.MaxPasswordLength} characters" });
        }

        var displayName = Trimmed(request.DisplayName);
        if (displayName is { Length: > MaxDisplayNameLength })
        {
            return Results.BadRequest(new { error = $"displayName must be at most {MaxDisplayNameLength} characters" });
        }

        var result = await store.CreateUserAsync(
            email, displayName, request.Role!, request.Password, CurrentUserId(context), cancellationToken);

        return result.Outcome switch
        {
            UserWriteOutcome.Ok => Results.Created($"{UsersPath}/{result.User!.Id}", result.User),
            UserWriteOutcome.Conflict => Results.Conflict(new { error = result.Message }),
            _ => Results.BadRequest(new { error = result.Message }),
        };
    }

    private static async Task<IResult> UpdateUserAsync(
        Guid id,
        HttpContext context,
        UserAdminStore store,
        UpdateUserRequest request,
        CancellationToken cancellationToken)
    {
        if (request.Role is not null && !Roles.IsValid(request.Role))
        {
            return Results.BadRequest(new { error = $"role must be one of: {string.Join(", ", Roles.All)}" });
        }

        var displayName = Trimmed(request.DisplayName);
        if (displayName is { Length: > MaxDisplayNameLength })
        {
            return Results.BadRequest(new { error = $"displayName must be at most {MaxDisplayNameLength} characters" });
        }

        if (request.Role is null && request.IsActive is null && request.DisplayName is null)
        {
            return Results.BadRequest(new { error = "nothing to change" });
        }

        var result = await store.UpdateUserAsync(
            id, displayName, request.Role, request.IsActive, CurrentUserId(context), cancellationToken);

        return result.Outcome switch
        {
            UserWriteOutcome.Ok => Results.Ok(result.User),
            // Another tenant's id is indistinguishable from one that never existed.
            UserWriteOutcome.NotFound => Results.NotFound(),
            _ => Results.Conflict(new { error = result.Message }),
        };
    }

    private static async Task<IResult> ResetPasswordAsync(
        Guid id,
        HttpContext context,
        UserAdminStore store,
        CancellationToken cancellationToken)
    {
        var result = await store.ResetPasswordAsync(id, CurrentUserId(context), cancellationToken);

        return result.Outcome switch
        {
            // The temporary password is returned once, to the admin who asked for the
            // reset. It is never stored in a readable form and never written to the audit
            // row.
            UserWriteOutcome.Ok => Results.Ok(new
            {
                user = result.User,
                temporaryPassword = result.TemporaryPassword,
                mustChangePassword = true,
            }),
            UserWriteOutcome.NotFound => Results.NotFound(),
            _ => Results.Conflict(new { error = result.Message }),
        };
    }

    private static async Task<IResult> UnlockAsync(
        Guid id, HttpContext context, RecoveryStore store, CancellationToken cancellationToken)
    {
        var actor = Guid.Parse(context.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        return await store.UnlockAsync(id, actor, cancellationToken)
            ? Results.NoContent()
            : Results.NotFound();
    }

    private static async Task<IResult> ListAuditAsync(
        UserAdminStore store,
        int? limit,
        int? offset,
        CancellationToken cancellationToken)
    {
        var rows = await store.ListAuditAsync(PageSize(limit), Skip(offset), cancellationToken);
        return Results.Ok(rows);
    }

    private static int PageSize(int? limit) => Math.Clamp(limit ?? DefaultPageSize, 1, MaxPageSize);

    private static int Skip(int? offset) => Math.Max(offset ?? 0, 0);

    private static Guid CurrentUserId(HttpContext context) =>
        Guid.Parse(context.User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? throw new InvalidOperationException("The authenticated principal has no user id."));

    private static string? Trimmed(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>
    /// The database stores emails lower-cased and trimmed (CK_users_email_lowercase), so
    /// the endpoint normalises before it compares or writes.
    /// </summary>
    private static string? NormalizeEmail(string? email)
    {
        var normalized = email?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(normalized) || normalized.Length > MaxEmailLength)
        {
            return null;
        }

        return normalized.Count(character => character == '@') == 1 &&
               !normalized.Contains(' ', StringComparison.Ordinal) &&
               !normalized.StartsWith('@') &&
               !normalized.EndsWith('@')
            ? normalized
            : null;
    }

    private sealed record CreateUserRequest(
        string? Email,
        string? DisplayName,
        string? Role,
        string? Password);

    private sealed record UpdateUserRequest(
        string? DisplayName,
        string? Role,
        bool? IsActive);
}
