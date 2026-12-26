namespace Bdaey.Api.Identity;

/// <summary>
/// A one-time password reset link.
///
/// The table holds the SHA-256 of the token, never the token: the raw value only ever
/// exists in the link handed to the administrator, and in the URL fragment the person
/// pastes into the form. It is single use through a conditional UPDATE on used_at, so
/// two requests presenting the same token cannot both succeed, and a new token for the
/// same account voids the older ones.
///
/// password_reset_tokens is a tenant table: ENABLE + FORCE row level security and the
/// policy password_reset_tokens_isolation. bdaey_app may read, insert and set used_at;
/// bdaey_platform may insert, which is how a platform administrator produces a link.
/// </summary>
public class PasswordResetToken
{
    public Guid TenantId { get; set; }

    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    /// <summary>SHA-256 of the token: exactly 32 bytes.</summary>
    public required byte[] TokenHash { get; set; }

    /// <summary>True when a platform administrator produced it, false for a shop owner.</summary>
    public bool CreatedByPlatform { get; set; }

    public DateTime ExpiresAt { get; set; }

    /// <summary>Set by the conditional UPDATE that consumes the token. Null until then.</summary>
    public DateTime? UsedAt { get; set; }

    public DateTime CreatedAt { get; set; }
}

/// <summary>
/// The password rules, in one place, because three endpoints set a password: an owner
/// creating an account, an administrator or owner resetting one, and the person
/// choosing their own through a reset link or a change.
/// </summary>
public static class PasswordPolicy
{
    public const int MinLength = 10;

    public const int MaxLength = 128;

    /// <summary>Null when the password is acceptable, otherwise the reason.</summary>
    public static string? Check(string? password, string email)
    {
        if (string.IsNullOrEmpty(password))
        {
            return "a password is required";
        }

        if (password.Length < MinLength)
        {
            return $"a password must be at least {MinLength} characters";
        }

        if (password.Length > MaxLength)
        {
            return $"a password must be at most {MaxLength} characters";
        }

        // A password equal to the email address is the first thing anyone tries.
        if (string.Equals(password.Trim(), email.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return "a password cannot be the email address";
        }

        return null;
    }
}
