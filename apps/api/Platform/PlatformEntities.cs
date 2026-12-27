namespace Bdaey.Api.Platform;

/// <summary>
/// A platform administrator: the bdaey staff account that provisions tenants. It is
/// deliberately not a user: it belongs to no tenant, it cannot open a tenant session,
/// and it lives in tables the application's tenant role has no grant on.
/// </summary>
public class PlatformAdmin
{
    public Guid Id { get; set; }

    public required string Email { get; set; }

    public required string PasswordHash { get; set; }

    /// <summary>
    /// The TOTP shared secret, AES-GCM encrypted with BDAEY_SECRETS_KEY. Null until
    /// two-factor setup is started; a row with a secret but no confirmation is not a
    /// second factor yet.
    /// </summary>
    public byte[]? TotpSecret { get; set; }

    public DateTime? TotpConfirmedAt { get; set; }

    /// <summary>
    /// The last TOTP step this account used. Consumed with a conditional UPDATE, so a
    /// code cannot be replayed even by two requests arriving together.
    /// </summary>
    public long? LastTotpStep { get; set; }

    public int FailedLoginCount { get; set; }

    public DateTime? LockedUntil { get; set; }

    /// <summary>
    /// Wrong codes, counted apart from the password's own counter. They are separate on
    /// purpose: a correct password resets its counter, and if the code shared it, four
    /// guesses then a fresh login would never lock anything.
    /// </summary>
    public int TotpFailedCount { get; set; }

    /// <summary>When the second step stops answering at all. Only a correct code clears it.</summary>
    public DateTime? TotpLockedUntil { get; set; }

    public bool IsActive { get; set; }

    public DateTime CreatedAt { get; set; }
}

/// <summary>
/// One platform login. A row exists after the password step, but it is not worth
/// anything until <see cref="MfaPassed"/> is set: every platform policy except the
/// TOTP endpoints and logout requires it.
/// </summary>
public class PlatformSession
{
    public byte[] TokenHash { get; set; } = [];

    public Guid AdminId { get; set; }

    public bool MfaPassed { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime LastSeenAt { get; set; }

    /// <summary>Absolute: eight hours from creation, never extended by activity.</summary>
    public DateTime ExpiresAt { get; set; }
}

/// <summary>A single-use recovery code, stored as a hash.</summary>
public class PlatformRecoveryCode
{
    public Guid AdminId { get; set; }

    public byte[] CodeHash { get; set; } = [];

    public DateTime? UsedAt { get; set; }
}

/// <summary>
/// The platform trail: what an administrator did, to which tenant. Append-only for
/// bdaey_platform (SELECT and INSERT only), the same rule audit_logs has for bdaey_app.
/// </summary>
public class PlatformAuditLog
{
    public long Id { get; set; }

    public Guid? AdminId { get; set; }

    public required string Action { get; set; }

    public Guid? SubjectTenantId { get; set; }

    public required string Details { get; set; }

    public DateTime CreatedAt { get; set; }
}

/// <summary>The platform actions written to platform_audit_logs.</summary>
public static class PlatformAuditActions
{
    public const string LoginSucceeded = "platform.login";
    public const string LoginFailed = "platform.login_failed";
    public const string TotpSetupStarted = "platform.totp_setup";
    public const string TotpConfirmed = "platform.totp_confirmed";
    public const string TotpFailed = "platform.totp_failed";
    public const string RecoveryCodeUsed = "platform.recovery_code_used";
    public const string LoggedOut = "platform.logout";
    public const string TenantCreated = "tenant.created";
    public const string TenantUpdated = "tenant.updated";
    public const string TenantDomainAdded = "tenant.domain_added";
    public const string TenantDomainRemoved = "tenant.domain_removed";
    public const string TenantOwnerCreated = "tenant.owner_created";
    public const string TenantUserResetLink = "tenant.user_reset_link";
}
