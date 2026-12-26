namespace Bdaey.Api.Identity;

/// <summary>
/// A logged-in browser. sessions has ENABLE + FORCE row level security and the
/// policy sessions_isolation
/// (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid), created
/// by the AddIdentityUsersAndSessions migration. bdaey_app holds SELECT, INSERT and
/// DELETE, plus UPDATE on last_seen_at only.
///
/// token_hash is the SHA-256 of the cookie value, never the cookie value itself, so
/// the table is useless to anyone who reads it. The row is tenant-scoped and joined
/// to users on (tenant_id, user_id): a cookie from another tenant matches nothing.
/// expires_at is absolute (14 days) and is never extended; last_seen_at is refreshed
/// at most once every five minutes and is bookkeeping, not a lifetime.
/// </summary>
public class Session
{
    public Guid TenantId { get; set; }

    /// <summary>
    /// The session's own id, so a person can see and revoke one session without ever
    /// holding its token. Unique per tenant; the primary key stays (tenant_id, token_hash).
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>SHA-256 of the cookie token: exactly 32 bytes.</summary>
    public required byte[] TokenHash { get; set; }

    public Guid UserId { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime LastSeenAt { get; set; }

    public DateTime ExpiresAt { get; set; }

    /// <summary>The address the session was created from, for the session list.</summary>
    public System.Net.IPAddress? Ip { get; set; }

    /// <summary>The user agent it was created with, truncated to what the column holds.</summary>
    public string? UserAgent { get; set; }
}
