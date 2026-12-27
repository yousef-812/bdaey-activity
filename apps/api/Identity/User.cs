namespace Bdaey.Api.Identity;

/// <summary>
/// A login account inside one tenant. users has ENABLE + FORCE row level security
/// and the policy users_isolation
/// (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid), created
/// by the AddIdentityUsersAndSessions migration. bdaey_app holds SELECT, INSERT and
/// UPDATE, so that policy is the only thing separating tenants' accounts.
///
/// email is stored lower-cased and trimmed (CK_users_email_lowercase), which is what
/// makes the unique index on (tenant_id, email) the login lookup key. password_hash
/// is an ASP.NET Core Identity V3 hash: the plaintext is never stored, and the hash
/// is never in a migration or a seed file.
/// </summary>
public class User
{
    public Guid TenantId { get; set; }

    public Guid Id { get; set; }

    /// <summary>Lower-cased, trimmed, at most 254 characters.</summary>
    public required string Email { get; set; }

    /// <summary>ASP.NET Core Identity V3 password hash.</summary>
    public required string PasswordHash { get; set; }

    /// <summary>owner, cashier or orders (CK_users_role). See <see cref="Roles"/>.</summary>
    public required string Role { get; set; }

    /// <summary>What the shop calls this person. Null until somebody sets it.</summary>
    public string? DisplayName { get; set; }

    /// <summary>
    /// Set when an admin created the account or reset its password: the session may only
    /// read /api/auth/me, change the password, or log out until it is cleared.
    /// </summary>
    public bool MustChangePassword { get; set; }

    /// <summary>
    /// Checked on every request: a deactivated user's sessions stop authenticating
    /// immediately, and deactivating also deletes them (UserAccounts.DeactivateAsync).
    /// </summary>
    public bool IsActive { get; set; }

    /// <summary>Consecutive failed logins; reset to 0 by a successful one.</summary>
    public int FailedLoginCount { get; set; }

    /// <summary>Set for 15 minutes on the fifth consecutive failure.</summary>
    public DateTime? LockedUntil { get; set; }

    public DateTime CreatedAt { get; set; }
}
