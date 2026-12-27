namespace Bdaey.Api.Identity;

/// <summary>
/// The action names written to audit_logs. A constant rather than a free string, so the
/// trail can be queried and so a typo cannot invent a new action.
/// </summary>
public static class AuditActions
{
    public const string UserCreated = "user.created";

    public const string UserUpdated = "user.updated";

    public const string UserPasswordReset = "user.password_reset";

    public const string PasswordChanged = "auth.password_changed";

    /// <summary>A wrong current password on the change-password endpoint. Kept, not rolled back.</summary>
    public const string PasswordChangeFailed = "auth.password_change_failed";

    /// <summary>A password set through a reset link, by whoever held the link.</summary>
    public const string PasswordReset = "auth.password_reset";

    /// <summary>An owner clearing a lockout.</summary>
    public const string UserUnlocked = "user.unlocked";
}

/// <summary>What an audit row points at.</summary>
public static class AuditTargets
{
    public const string User = "user";
}

/// <summary>Claim types this application adds to the authenticated principal.</summary>
public static class IdentityClaims
{
    /// <summary>"true" while the account must change its password before doing anything else.</summary>
    public const string MustChangePassword = "bdaey:must_change_password";
}
