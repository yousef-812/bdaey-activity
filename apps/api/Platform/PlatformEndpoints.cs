using System.Security.Claims;
using Npgsql;
using System.Text.Json;
using Bdaey.Api.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;

namespace Bdaey.Api.Platform;

/// <summary>
/// The platform API. Two groups on purpose:
///
/// - <c>/api/platform</c> requires a session that has passed the second factor. Every
///   endpoint mapped on this group inherits that, so an endpoint added here later fails
///   closed by default.
/// - the pre-second-factor endpoints (login, the TOTP steps, logout) are mapped outside
///   it and require only a session, which is the whole point of them.
/// </summary>
public static class PlatformEndpoints
{
    public const string LoginPath = "/api/platform/auth/login";
    public const string TotpPath = "/api/platform/auth/totp";
    public const string TotpSetupPath = "/api/platform/auth/totp/setup";
    public const string TotpConfirmPath = "/api/platform/auth/totp/confirm";
    public const string LogoutPath = "/api/platform/auth/logout";
    public const string MePath = "/api/platform/auth/me";

    /// <summary>The policy every endpoint in the platform group requires.</summary>
    public const string TenantsPath = "/api/platform/tenants";

    public const string MfaPolicy = "platform-mfa";

    private const int MaxBodyBytes = 4096;

    /// <summary>The second step's own budget, separate from login's.</summary>
    public const string TotpRateLimitPolicy = "platform-totp";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static IEndpointRouteBuilder MapPlatformEndpoints(this IEndpointRouteBuilder endpoints)
    {
        // Pre-second-factor: a session, and nothing more.
        // Each of these names a policy on purpose: naming one is how an endpoint opts
        // out of the fallback policy, which requires the second factor on this host.
        endpoints.MapPost(LoginPath, LoginAsync).AllowAnonymous().RequireRateLimiting("login");
        endpoints.MapPost(LogoutPath, LogoutAsync).RequireAuthorization(PlatformPolicies.Authenticated);
        // The second factor's own routes are limited like login: a six-digit code is worth
        // guessing if nothing counts the guesses, and the counter alone answers too slowly
        // when a hundred requests arrive together.
        endpoints.MapPost(TotpPath, TotpAsync)
            .RequireAuthorization(PlatformPolicies.Authenticated)
            .RequireRateLimiting(TotpRateLimitPolicy);
        endpoints.MapPost(TotpSetupPath, TotpSetupAsync)
            .RequireAuthorization(PlatformPolicies.Authenticated)
            .RequireRateLimiting(TotpRateLimitPolicy);
        endpoints.MapPost(TotpConfirmPath, TotpConfirmAsync)
            .RequireAuthorization(PlatformPolicies.Authenticated)
            .RequireRateLimiting(TotpRateLimitPolicy);

        // Everything else: authenticated and past the second factor.
        var group = endpoints.MapGroup("/api/platform").RequireAuthorization(MfaPolicy);

        group.MapGet("/auth/me", Me);
        group.MapGet("/audit", ListAuditAsync);

        // Tenant provisioning. Everything here is in the group, so it requires the second
        // factor like the rest of the platform API.
        // Coupons: issued and listed here, redeemed by the signup form.
        group.MapGet(Onboarding.CouponEndpoints.PlatformPath, Onboarding.CouponEndpoints.ListAsync);
        group.MapPost(Onboarding.CouponEndpoints.PlatformPath, Onboarding.CouponEndpoints.CreateAsync);

        // The people who filled the signup form, so nobody reads a table by hand.
        group.MapGet(Onboarding.EnquiryEndpoints.PlatformPath, Onboarding.EnquiryEndpoints.ListAsync);

        // Shops that asked to leave. Nothing deletes them: the list is what reminds us.
        group.MapGet("/deletion-requests", Leaving.LeavingEndpoints.ListPendingAsync);

        group.MapGet("/tenants", ListTenantsAsync);
        group.MapPost("/tenants", CreateTenantAsync);
        group.MapGet("/tenants/{id:guid}", GetTenantAsync);
        group.MapPatch("/tenants/{id:guid}", UpdateTenantAsync);
        group.MapPost("/tenants/{id:guid}/domains", AddDomainAsync);
        group.MapDelete("/tenants/{id:guid}/domains/{host}", RemoveDomainAsync);
        group.MapPost("/tenants/{id:guid}/owner", AddOwnerAsync);
        group.MapPost("/tenants/{id:guid}/users/{userId:guid}/reset-link", CreateResetLinkAsync);

        return endpoints;
    }

    private static async Task<IResult> LoginAsync(
        HttpContext context,
        PlatformStore store,
        IPasswordHasher<PlatformAdmin> hasher,
        CsrfKey csrfKey,
        CancellationToken cancellationToken)
    {
        if (!IsJsonContentType(context.Request.ContentType))
        {
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        }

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

        var attempt = await store.ReserveLoginAttemptAsync(email, cancellationToken);
        if (attempt is null)
        {
            PlatformStore.SpendVerificationTime(credentials.Value.Password);
            return InvalidCredentials();
        }

        var admin = new PlatformAdmin
        {
            Id = attempt.AdminId,
            Email = attempt.Email,
            PasswordHash = attempt.PasswordHash,
        };

        if (hasher.VerifyHashedPassword(admin, attempt.PasswordHash, credentials.Value.Password)
            == PasswordVerificationResult.Failed)
        {
            // The counter has already recorded the failure; it has to survive the 401.
            store.CommitOnClientError();
            return InvalidCredentials();
        }


        // The password step ends here. The session it creates is worth nothing until a
        // code has been presented: every platform policy except the TOTP steps and
        // logout requires mfa_passed.
        var token = PlatformToken.Create();
        await store.CreateSessionAsync(attempt.AdminId, PlatformToken.Hash(token), mfaPassed: false, cancellationToken);

        context.Response.Cookies.Append(PlatformSessionCookie.Name, token, PlatformSessionCookie.Options());

        return Results.Ok(new
        {
            mfaRequired = true,
            totpSetUp = attempt.TotpConfirmed,
            csrfToken = CsrfTokens.Compute(csrfKey.Key, token, PlatformSessionCookie.CsrfPrefix),
        });
    }

    /// <summary>The second step: a TOTP code, or a recovery code in its place.</summary>
    private static async Task<IResult> TotpAsync(
        HttpContext context,
        PlatformStore store,
        SecretsKey secretsKey,
        CsrfKey csrfKey,
        CancellationToken cancellationToken)
    {
        var adminId = CurrentAdminId(context);
        if (adminId is null)
        {
            return Results.Unauthorized();
        }

        var body = await ReadJsonAsync(context.Request, cancellationToken);
        if (body is null)
        {
            return Results.BadRequest(new { error = "a code is required" });
        }

        var code = body.Value.TryGetProperty("code", out var codeElement) ? codeElement.GetString() : null;
        var recoveryCode = body.Value.TryGetProperty("recoveryCode", out var recoveryElement)
            ? recoveryElement.GetString()
            : null;

        // The attempt is taken before the code is looked at: two parallel guesses cannot both
        // find the budget open, because the reservation is the same statement that counts.
        if (!await store.ReserveTotpAttemptAsync(adminId.Value, cancellationToken))
        {
            return InvalidCredentials();
        }

        var state = await store.ReadTotpStateAsync(adminId.Value, cancellationToken);
        if (state is null)
        {
            return Results.Unauthorized();
        }

        if (!string.IsNullOrEmpty(recoveryCode))
        {
            var hash = PlatformStore.HashRecoveryCode(recoveryCode);

            if (!await store.ConsumeRecoveryCodeAsync(adminId.Value, hash, cancellationToken))
            {
                await store.WriteAuditAsync(
                    PlatformAuditActions.TotpFailed, adminId, null, new { method = "recovery_code" }, cancellationToken);
                store.CommitOnClientError();
                return InvalidCredentials();
            }

            await store.WriteAuditAsync(
                PlatformAuditActions.RecoveryCodeUsed, adminId, null, new { }, cancellationToken);

            return await CompleteMfaAsync(context, store, csrfKey, adminId.Value, cancellationToken);
        }

        if (state.SealedSecret is null || state.ConfirmedAt is null)
        {
            return Results.BadRequest(new { error = "no second factor is set up" });
        }

        var secret = new SecretBox(secretsKey).Open(state.SealedSecret);
        if (!Totp.TryVerify(secret, code ?? string.Empty, DateTimeOffset.UtcNow, out var step))
        {
            await store.WriteAuditAsync(
                PlatformAuditActions.TotpFailed, adminId, null, new { method = "totp" }, cancellationToken);
            store.CommitOnClientError();
            return InvalidCredentials();
        }

        // One conditional UPDATE decides the replay: of two requests with the same code,
        // exactly one consumes the step.
        if (!await store.ConsumeStepAsync(adminId.Value, step, cancellationToken))
        {
            await store.WriteAuditAsync(
                PlatformAuditActions.TotpFailed, adminId, null, new { method = "totp", reason = "replayed" },
                cancellationToken);
            store.CommitOnClientError();
            return InvalidCredentials();
        }

        return await CompleteMfaAsync(context, store, csrfKey, adminId.Value, cancellationToken);
    }

    /// <summary>Starts two-factor setup: a fresh secret, unconfirmed, shown as a URI.</summary>
    private static async Task<IResult> TotpSetupAsync(
        HttpContext context,
        PlatformStore store,
        SecretsKey secretsKey,
        CsrfKey csrfKey,
        CancellationToken cancellationToken)
    {
        var adminId = CurrentAdminId(context);
        if (adminId is null)
        {
            return Results.Unauthorized();
        }

        var secret = Totp.CreateSecret();
        if (!await store.SetPendingSecretAsync(adminId.Value, new SecretBox(secretsKey).Seal(secret), cancellationToken))
        {
            // Already enrolled: a password alone does not get to replace the second factor.
            return Results.Conflict(new { error = "this account already has a second factor" });
        }

        await store.WriteAuditAsync(
            PlatformAuditActions.TotpSetupStarted, adminId, null, new { }, cancellationToken);

        return Results.Ok(new
        {
            secret,
            otpauthUri = Totp.OtpAuthUri("bdaey", CurrentEmail(context) ?? "platform", secret),
            digits = Totp.Digits,
            periodSeconds = Totp.StepSeconds,
            csrfToken = CsrfToken(context, csrfKey),
        });
    }

    /// <summary>
    /// Confirms the second factor with a code from the new secret, and hands over the ten
    /// recovery codes once. The confirming step is consumed, so the same code cannot then
    /// be used to sign in.
    /// </summary>
    private static async Task<IResult> TotpConfirmAsync(
        HttpContext context,
        PlatformStore store,
        SecretsKey secretsKey,
        CsrfKey csrfKey,
        CancellationToken cancellationToken)
    {
        var adminId = CurrentAdminId(context);
        if (adminId is null)
        {
            return Results.Unauthorized();
        }

        if (!await store.ReserveTotpAttemptAsync(adminId.Value, cancellationToken))
        {
            return InvalidCredentials();
        }

        var body = await ReadJsonAsync(context.Request, cancellationToken);
        string? code = null;
        if (body is not null && body.Value.TryGetProperty("code", out var element))
        {
            code = element.GetString();
        }

        if (string.IsNullOrEmpty(code))
        {
            return Results.BadRequest(new { error = "a code is required" });
        }

        var state = await store.ReadTotpStateAsync(adminId.Value, cancellationToken);
        if (state?.SealedSecret is null)
        {
            return Results.BadRequest(new { error = "start the setup first" });
        }

        var secret = new SecretBox(secretsKey).Open(state.SealedSecret);
        if (!Totp.TryVerify(secret, code, DateTimeOffset.UtcNow, out var step))
        {
            await store.WriteAuditAsync(
                PlatformAuditActions.TotpFailed, adminId, null, new { method = "confirm" }, cancellationToken);
            store.CommitOnClientError();
            return InvalidCredentials();
        }

        if (!await store.ConsumeStepAsync(adminId.Value, step, cancellationToken))
        {
            return InvalidCredentials();
        }

        if (!await store.ConfirmTotpAsync(adminId.Value, step, cancellationToken))
        {
            // The account was enrolled between the read and the write: the confirmation is
            // refused rather than replacing the factor that is already in use.
            return Results.Conflict(new { error = "this account already has a second factor" });
        }

        await store.RecordMfaSuccessAsync(adminId.Value, cancellationToken);

        var codes = PlatformStore.CreateRecoveryCodes();
        var hashes = codes.Select(PlatformStore.HashRecoveryCode).ToList();
        await store.ReplaceRecoveryCodesAsync(adminId.Value, hashes, cancellationToken);

        await store.WriteAuditAsync(
            PlatformAuditActions.TotpConfirmed, adminId, null, new { }, cancellationToken);

        // The confirming code proved possession, so this session is now a full one, and
        // the token it had is replaced. The recovery codes are shown here and only here.
        var token = await RotateToMfaAsync(context, store, adminId.Value, cancellationToken);
        return Results.Ok(new
        {
            recoveryCodes = codes,
            mfaPassed = true,
            csrfToken = CsrfTokens.Compute(csrfKey.Key, token, PlatformSessionCookie.CsrfPrefix),
        });
    }

    private static async Task<IResult> LogoutAsync(
        HttpContext context,
        PlatformStore store,
        CancellationToken cancellationToken)
    {
        var token = context.Request.Cookies[PlatformSessionCookie.Name];
        if (!string.IsNullOrEmpty(token))
        {
            await store.DeleteSessionAsync(PlatformToken.Hash(token), cancellationToken);
        }

        context.Response.Cookies.Delete(PlatformSessionCookie.Name, PlatformSessionCookie.DeletionOptions());
        return Results.NoContent();
    }

    private static async Task<IResult> Me(
        HttpContext context,
        PlatformStore store,
        CsrfKey csrfKey,
        CancellationToken cancellationToken)
    {
        var adminId = CurrentAdminId(context);
        if (adminId is null)
        {
            return Results.Unauthorized();
        }

        var state = await store.ReadTotpStateAsync(adminId.Value, cancellationToken);

        return Results.Ok(new
        {
            admin = new
            {
                id = adminId.Value,
                email = CurrentEmail(context),
                mfaPassed = context.User.FindFirst(PlatformClaims.MfaPassed)?.Value == "true",
                totpConfirmed = state?.ConfirmedAt is not null,
            },
            csrfToken = CsrfToken(context, csrfKey),
        });
    }

    private static async Task<IResult> ListAuditAsync(
        PlatformDb db,
        int? limit,
        int? offset,
        CancellationToken cancellationToken)
    {
        var pageSize = Math.Clamp(limit ?? 50, 1, 200);
        var skip = Math.Max(offset ?? 0, 0);

        var rows = await db.ReadAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    select id, admin_id, action, subject_tenant_id, details::text, created_at
                    from platform_audit_logs
                    order by created_at desc, id desc
                    limit @limit offset @offset
                    """;
                command.Parameters.AddWithValue("@limit", pageSize);
                command.Parameters.AddWithValue("@offset", skip);

                var result = new List<object>();
                await using var reader = await command.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    result.Add(new
                    {
                        id = reader.GetInt64(0),
                        adminId = reader.IsDBNull(1) ? (Guid?)null : reader.GetGuid(1),
                        action = reader.GetString(2),
                        subjectTenantId = reader.IsDBNull(3) ? (Guid?)null : reader.GetGuid(3),
                        details = JsonSerializer.Deserialize<JsonElement>(reader.GetString(4)),
                        createdAt = reader.GetDateTime(5),
                    });
                }

                return result;
            },
            cancellationToken);

        return Results.Ok(rows);
    }

    private static async Task<IResult> ListTenantsAsync(
        PlatformTenantStore store, int? limit, int? offset, CancellationToken cancellationToken)
    {
        var pageSize = Math.Clamp(limit ?? 50, 1, 200);
        var skip = Math.Max(offset ?? 0, 0);
        return Results.Ok(await store.ListAsync(pageSize, skip, cancellationToken));
    }

    private static async Task<IResult> GetTenantAsync(
        Guid id, PlatformTenantStore store, CancellationToken cancellationToken)
    {
        var tenant = await store.GetAsync(id, cancellationToken);
        return tenant is null ? Results.NotFound() : Results.Ok(tenant);
    }

    private static async Task<IResult> CreateTenantAsync(
        HttpContext context,
        PlatformTenantStore store,
        CreateTenantRequest request,
        CancellationToken cancellationToken)
    {
        var adminId = CurrentAdminId(context);
        if (adminId is null)
        {
            return Results.Unauthorized();
        }

        var result = await store.CreateAsync(
            request.Name, request.Status, request.Host, request.OwnerEmail, adminId.Value, cancellationToken);

        return result.Outcome switch
        {
            // The temporary password is returned once, to the administrator who created
            // the account. It is never stored in a readable form and never audited.
            PlatformWriteOutcome.Ok => Results.Created($"/api/platform/tenants/{result.Tenant!.Id}", new
            {
                tenant = result.Tenant,
                owner = new { id = result.UserId, temporaryPassword = result.TemporaryPassword, mustChangePassword = true },
            }),
            PlatformWriteOutcome.Conflict => Results.Conflict(new { error = result.Message }),
            PlatformWriteOutcome.NotFound => Results.NotFound(),
            _ => Results.BadRequest(new { error = result.Message }),
        };
    }

    private static async Task<IResult> UpdateTenantAsync(
        Guid id,
        HttpContext context,
        PlatformTenantStore store,
        UpdateTenantRequest request,
        CancellationToken cancellationToken)
    {
        var adminId = CurrentAdminId(context);
        if (adminId is null)
        {
            return Results.Unauthorized();
        }

        var result = await store.UpdateAsync(id, request.Name, request.Status, adminId.Value, cancellationToken);
        return result.Outcome switch
        {
            PlatformWriteOutcome.Ok => Results.Ok(result.Tenant),
            PlatformWriteOutcome.NotFound => Results.NotFound(),
            PlatformWriteOutcome.Conflict => Results.Conflict(new { error = result.Message }),
            _ => Results.BadRequest(new { error = result.Message }),
        };
    }

    private static async Task<IResult> AddDomainAsync(
        Guid id,
        HttpContext context,
        PlatformTenantStore store,
        AddDomainRequest request,
        CancellationToken cancellationToken)
    {
        var adminId = CurrentAdminId(context);
        if (adminId is null)
        {
            return Results.Unauthorized();
        }

        var result = await store.AddDomainAsync(id, request.Host, adminId.Value, cancellationToken);
        return result.Outcome switch
        {
            PlatformWriteOutcome.Ok => Results.Ok(result.Tenant),
            PlatformWriteOutcome.NotFound => Results.NotFound(),
            PlatformWriteOutcome.Conflict => Results.Conflict(new { error = result.Message }),
            _ => Results.BadRequest(new { error = result.Message }),
        };
    }

    private static async Task<IResult> RemoveDomainAsync(
        Guid id,
        string host,
        HttpContext context,
        PlatformTenantStore store,
        CancellationToken cancellationToken)
    {
        var adminId = CurrentAdminId(context);
        if (adminId is null)
        {
            return Results.Unauthorized();
        }

        var result = await store.RemoveDomainAsync(id, host, adminId.Value, cancellationToken);
        return result.Outcome switch
        {
            PlatformWriteOutcome.Ok => Results.Ok(result.Tenant),
            PlatformWriteOutcome.NotFound => Results.NotFound(),
            PlatformWriteOutcome.Conflict => Results.Conflict(new { error = result.Message }),
            _ => Results.BadRequest(new { error = result.Message }),
        };
    }

    private static async Task<IResult> AddOwnerAsync(
        Guid id,
        HttpContext context,
        PlatformTenantStore store,
        AddOwnerRequest request,
        CancellationToken cancellationToken)
    {
        var adminId = CurrentAdminId(context);
        if (adminId is null)
        {
            return Results.Unauthorized();
        }

        var result = await store.AddOwnerAsync(id, request.Email, adminId.Value, cancellationToken);
        return result.Outcome switch
        {
            PlatformWriteOutcome.Ok => Results.Ok(new
            {
                tenant = result.Tenant,
                owner = new { id = result.UserId, temporaryPassword = result.TemporaryPassword, mustChangePassword = true },
            }),
            PlatformWriteOutcome.NotFound => Results.NotFound(),
            PlatformWriteOutcome.Conflict => Results.Conflict(new { error = result.Message }),
            _ => Results.BadRequest(new { error = result.Message }),
        };
    }

    private static async Task<IResult> CreateResetLinkAsync(
        Guid id,
        Guid userId,
        HttpContext context,
        PlatformTenantStore store,
        CancellationToken cancellationToken)
    {
        var adminId = CurrentAdminId(context);
        if (adminId is null)
        {
            return Results.Unauthorized();
        }

        (string Link, DateTime ExpiresAt)? result;
        try
        {
            result = await store.CreateResetLinkAsync(id, userId, adminId.Value, cancellationToken);
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            // The advisory lock makes this unreachable. If it ever happens it is a race that
            // was lost, not a server fault: nothing was written, and the administrator can ask
            // again rather than being handed a 500.
            return Results.Conflict(new { error = "reset_link_race" });
        }

        if (result is null)
        {
            return Results.NotFound();
        }

        // The link is returned once, to the administrator who asked for it. There is no
        // email provider in this build, so handing it over is the delivery.
        return Results.Ok(new { link = result.Value.Link, expiresAt = result.Value.ExpiresAt });
    }

    private sealed record CreateTenantRequest(string? Name, string? Status, string? Host, string? OwnerEmail);

    private sealed record UpdateTenantRequest(string? Name, string? Status);

    private sealed record AddDomainRequest(string? Host);

    private sealed record AddOwnerRequest(string? Email);

    /// <summary>The response every successful second-factor step returns.</summary>
    private static async Task<IResult> CompleteMfaAsync(
        HttpContext context,
        PlatformStore store,
        CsrfKey csrfKey,
        Guid adminId,
        CancellationToken cancellationToken)
    {
        // A correct code is the only thing that gives the attempts back.
        await store.RecordMfaSuccessAsync(adminId, cancellationToken);

        var token = await RotateToMfaAsync(context, store, adminId, cancellationToken);
        return Results.Ok(new
        {
            mfaPassed = true,
            csrfToken = CsrfTokens.Compute(csrfKey.Key, token, PlatformSessionCookie.CsrfPrefix),
        });
    }

    /// <summary>
    /// Ends the half-authenticated session and issues a new one that has passed the
    /// second factor, returning the new token so the caller can hand over its CSRF
    /// token. The token changes on purpose: one that leaked before the code was
    /// presented cannot be upgraded into a full session.
    /// </summary>
    private static async Task<string> RotateToMfaAsync(
        HttpContext context,
        PlatformStore store,
        Guid adminId,
        CancellationToken cancellationToken)
    {
        var old = context.Request.Cookies[PlatformSessionCookie.Name];
        if (!string.IsNullOrEmpty(old))
        {
            await store.DeleteSessionAsync(PlatformToken.Hash(old), cancellationToken);
        }

        var token = PlatformToken.Create();
        await store.CreateSessionAsync(adminId, PlatformToken.Hash(token), mfaPassed: true, cancellationToken);
        context.Response.Cookies.Append(PlatformSessionCookie.Name, token, PlatformSessionCookie.Options());
        return token;
    }

    private static IResult InvalidCredentials() =>
        Results.Json(new { error = "invalid_credentials" }, statusCode: StatusCodes.Status401Unauthorized);

    private static Guid? CurrentAdminId(HttpContext context) =>
        Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    private static string? CurrentEmail(HttpContext context) => context.User.FindFirstValue(ClaimTypes.Email);

    private static string? CsrfToken(HttpContext context, CsrfKey csrfKey)
    {
        var token = context.Request.Cookies[PlatformSessionCookie.Name];
        return string.IsNullOrEmpty(token)
            ? null
            : CsrfTokens.Compute(csrfKey.Key, token, PlatformSessionCookie.CsrfPrefix);
    }

    private static bool IsJsonContentType(string? contentType) =>
        contentType is not null &&
        contentType.Contains("application/json", StringComparison.OrdinalIgnoreCase);

    private static async Task<(string Email, string Password)?> ReadCredentialsAsync(
        HttpRequest request,
        CancellationToken cancellationToken)
    {
        var body = await ReadBodyAsync(request, cancellationToken);
        if (body is null)
        {
            return null;
        }

        var email = body.Value.TryGetProperty("email", out var emailElement) ? emailElement.GetString() : null;
        var password = body.Value.TryGetProperty("password", out var passwordElement)
            ? passwordElement.GetString()
            : null;

        return string.IsNullOrEmpty(email) || string.IsNullOrEmpty(password) ? null : (email, password);
    }

    private static async Task<JsonElement?> ReadJsonAsync(HttpRequest request, CancellationToken cancellationToken) =>
        await ReadBodyAsync(request, cancellationToken);

    private static async Task<JsonElement?> ReadBodyAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[1024];
        int read;
        while ((read = await request.Body.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > MaxBodyBytes)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        if (buffer.Length == 0)
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(buffer.ToArray());
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
