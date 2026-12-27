using System.Security.Cryptography;
using Bdaey.Api.Tenancy;
using Microsoft.AspNetCore.Identity;
using Npgsql;

namespace Bdaey.Api.Identity;

/// <summary>A session as the account's own session list shows it.</summary>
public sealed record SessionRecord(
    Guid Id,
    DateTime CreatedAt,
    DateTime LastSeenAt,
    DateTime ExpiresAt,
    string? Ip,
    string? UserAgent,
    bool Current);

/// <summary>What a reset attempt ended in. There is one failure, not several.</summary>
public enum ResetOutcome
{
    Ok,

    /// <summary>Unknown, expired, used, superseded or another tenant's token: all the same.</summary>
    InvalidToken,

    /// <summary>The new password breaks a rule, so nothing was consumed.</summary>
    WeakPassword,
}

public sealed record ResetResult(ResetOutcome Outcome, string? Message = null);

/// <summary>
/// Password recovery and session control for a signed-in user or their owner.
///
/// The reset token is 32 random bytes handed over once, stored as its SHA-256, valid for
/// thirty minutes, and consumed by one conditional UPDATE on used_at, so two requests
/// presenting the same token cannot both succeed. Every failure is the same failure:
/// nothing here says whether a token ever existed, which account it belonged to, or
/// whether it had expired.
/// </summary>
public sealed class RecoveryStore
{
    /// <summary>How long a reset link lives.</summary>
    public static readonly TimeSpan ResetTokenLifetime = TimeSpan.FromMinutes(30);

    private readonly TenantSession _session;
    private readonly TenantDb _db;
    private readonly IPasswordHasher<User> _hasher;

    public RecoveryStore(TenantSession session, TenantDb db, IPasswordHasher<User> hasher)
    {
        _session = session;
        _db = db;
        _hasher = hasher;
    }

    /// <summary>
    /// Issues a reset token for one user of this tenant and returns the raw value, which
    /// is the only time it exists in readable form. Any unused token that user already
    /// had is voided first, so a link someone else intercepted stops working the moment a
    /// new one is asked for.
    /// </summary>
    public Task<string?> CreateResetTokenAsync(
        Guid userId, bool createdByPlatform, CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                await using (var exists = connection.CreateCommand())
                {
                    exists.Transaction = transaction;
                    // The row lock, not just a look: two issues for one user take turns, so the
                    // second voids the first one's token before it inserts its own, and the
                    // partial unique index never has two live rows to refuse.
                    exists.CommandText =
                        "select 1 from users where tenant_id = @tenantId and id = @id for update";
                    exists.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    exists.Parameters.AddWithValue("@id", userId);
                    if (await exists.ExecuteScalarAsync(ct) is null)
                    {
                        return null;
                    }
                }

                // Void the older ones. used_at is the only column the app may update, and
                // stamping it is exactly what "no longer usable" means.
                await using (var void_ = connection.CreateCommand())
                {
                    void_.Transaction = transaction;
                    void_.CommandText = """
                        update password_reset_tokens
                        set used_at = now()
                        where tenant_id = @tenantId and user_id = @id and used_at is null
                        """;
                    void_.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    void_.Parameters.AddWithValue("@id", userId);
                    await void_.ExecuteNonQueryAsync(ct);
                }

                var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
                    .TrimEnd('=').Replace('+', '-').Replace('/', '_');

                await using var insert = connection.CreateCommand();
                insert.Transaction = transaction;
                insert.CommandText = """
                    insert into password_reset_tokens
                        (tenant_id, user_id, token_hash, created_by_platform, expires_at)
                    values (@tenantId, @userId, @hash, @platform, now() + @lifetime)
                    """;
                insert.Parameters.AddWithValue("@tenantId", _session.TenantId);
                insert.Parameters.AddWithValue("@userId", userId);
                insert.Parameters.AddWithValue("@hash", HashToken(token));
                insert.Parameters.AddWithValue("@platform", createdByPlatform);
                insert.Parameters.AddWithValue("@lifetime", ResetTokenLifetime);
                await insert.ExecuteNonQueryAsync(ct);

                return token;
            },
            cancellationToken);

    /// <summary>
    /// Consumes a token and sets the new password. The account's sessions are all deleted
    /// and its lock is cleared: the point of a reset is that nobody else is still holding
    /// the account.
    /// </summary>
    public Task<ResetResult> ConsumeResetTokenAsync(
        string token, string? newPassword, CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                var hash = HashToken(token);

                Guid userId;
                string email;
                await using (var find = connection.CreateCommand())
                {
                    find.Transaction = transaction;
                    find.CommandText = """
                        select t.user_id, u.email
                        from password_reset_tokens t
                        join users u on u.tenant_id = t.tenant_id and u.id = t.user_id
                        where t.tenant_id = @tenantId
                          and t.token_hash = @hash
                          and t.used_at is null
                          and t.expires_at > now()
                          and u.is_active
                        for update of t
                        """;
                    find.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    find.Parameters.AddWithValue("@hash", hash);

                    await using var reader = await find.ExecuteReaderAsync(ct);
                    if (!await reader.ReadAsync(ct))
                    {
                        return new ResetResult(ResetOutcome.InvalidToken);
                    }

                    userId = reader.GetGuid(0);
                    email = reader.GetString(1);
                }

                // The password rules are checked before the token is spent, so a mistyped
                // weak password does not burn the link.
                if (PasswordPolicy.Check(newPassword, email) is { } problem)
                {
                    return new ResetResult(ResetOutcome.WeakPassword, problem);
                }

                // One conditional UPDATE is the single-use guarantee: of two requests with
                // the same token, exactly one matches and the other updates nothing.
                await using (var consume = connection.CreateCommand())
                {
                    consume.Transaction = transaction;
                    consume.CommandText = """
                        update password_reset_tokens
                        set used_at = now()
                        where tenant_id = @tenantId and token_hash = @hash and used_at is null
                        """;
                    consume.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    consume.Parameters.AddWithValue("@hash", hash);
                    if (await consume.ExecuteNonQueryAsync(ct) != 1)
                    {
                        return new ResetResult(ResetOutcome.InvalidToken);
                    }
                }

                var passwordHash = _hasher.HashPassword(
                    new User { Id = userId, Email = email, PasswordHash = string.Empty, Role = Roles.Owner },
                    newPassword!);

                await using (var update = connection.CreateCommand())
                {
                    update.Transaction = transaction;
                    update.CommandText = """
                        update users
                        set password_hash = @hash,
                            must_change_password = false,
                            failed_login_count = 0,
                            locked_until = null
                        where tenant_id = @tenantId and id = @id
                        """;
                    update.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    update.Parameters.AddWithValue("@id", userId);
                    update.Parameters.AddWithValue("@hash", passwordHash);
                    await update.ExecuteNonQueryAsync(ct);
                }

                // Every session goes, including the one the reset was requested from: a
                // reset is how an account is taken back.
                await using (var sessions = connection.CreateCommand())
                {
                    sessions.Transaction = transaction;
                    sessions.CommandText = "delete from sessions where tenant_id = @tenantId and user_id = @id";
                    sessions.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    sessions.Parameters.AddWithValue("@id", userId);
                    await sessions.ExecuteNonQueryAsync(ct);
                }

                await using (var audit = connection.CreateCommand())
                {
                    audit.Transaction = transaction;
                    audit.CommandText = """
                        insert into audit_logs (tenant_id, actor_user_id, action, target_type, target_id, details)
                        values (@tenantId, null, @action, 'user', @targetId, cast(@details as jsonb))
                        """;
                    audit.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    audit.Parameters.AddWithValue("@action", AuditActions.PasswordReset);
                    audit.Parameters.AddWithValue("@targetId", userId);
                    audit.Parameters.AddWithValue("@details", "{\"method\":\"reset_link\"}");
                    await audit.ExecuteNonQueryAsync(ct);
                }

                return new ResetResult(ResetOutcome.Ok);
            },
            cancellationToken);

    /// <summary>The sessions of one user, newest first, with the caller's own marked.</summary>
    public Task<List<SessionRecord>> ListSessionsAsync(
        Guid userId, byte[]? currentTokenHash, CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    select id, created_at, last_seen_at, expires_at,
                           host(ip), user_agent,
                           token_hash = @current
                    from sessions
                    where tenant_id = @tenantId
                      and user_id = @userId
                      and expires_at > now()
                    order by created_at desc
                    """;
                command.Parameters.AddWithValue("@tenantId", _session.TenantId);
                command.Parameters.AddWithValue("@userId", userId);
                command.Parameters.AddWithValue("@current", (object?)currentTokenHash ?? DBNull.Value);

                var sessions = new List<SessionRecord>();
                await using var reader = await command.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    sessions.Add(new SessionRecord(
                        reader.GetGuid(0),
                        reader.GetDateTime(1),
                        reader.GetDateTime(2),
                        reader.GetDateTime(3),
                        reader.IsDBNull(4) ? null : reader.GetString(4),
                        reader.IsDBNull(5) ? null : reader.GetString(5),
                        !reader.IsDBNull(6) && reader.GetBoolean(6)));
                }

                return sessions;
            },
            cancellationToken);

    /// <summary>Ends one of the user's own sessions. Another user's id finds nothing.</summary>
    public Task<bool> RevokeSessionAsync(Guid userId, Guid sessionId, CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    delete from sessions
                    where tenant_id = @tenantId and user_id = @userId and id = @id
                    """;
                command.Parameters.AddWithValue("@tenantId", _session.TenantId);
                command.Parameters.AddWithValue("@userId", userId);
                command.Parameters.AddWithValue("@id", sessionId);
                return await command.ExecuteNonQueryAsync(ct) == 1;
            },
            cancellationToken);

    /// <summary>Ends every session except the one making the request.</summary>
    public Task<int> RevokeOtherSessionsAsync(
        Guid userId, byte[]? currentTokenHash, CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    delete from sessions
                    where tenant_id = @tenantId
                      and user_id = @userId
                      and (@current is null or token_hash <> @current)
                    """;
                command.Parameters.AddWithValue("@tenantId", _session.TenantId);
                command.Parameters.AddWithValue("@userId", userId);
                command.Parameters.AddWithValue("@current", (object?)currentTokenHash ?? DBNull.Value);
                return await command.ExecuteNonQueryAsync(ct);
            },
            cancellationToken);
    /// <summary>
    /// Clears a lockout, which is the one thing an owner can do about it. The audit row is
    /// written in the same transaction as the clear, so an unlocked account always has a
    /// name and a time against it.
    /// </summary>
    public Task<bool> UnlockAsync(Guid userId, Guid actorUserId, CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                await using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText = """
                        update users
                        set failed_login_count = 0, locked_until = null
                        where tenant_id = @tenantId and id = @id
                        """;
                    command.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    command.Parameters.AddWithValue("@id", userId);
                    if (await command.ExecuteNonQueryAsync(ct) != 1)
                    {
                        return false;
                    }
                }

                await using (var audit = connection.CreateCommand())
                {
                    audit.Transaction = transaction;
                    audit.CommandText = """
                        insert into audit_logs (tenant_id, actor_user_id, action, target_type, target_id, details)
                        values (@tenantId, @actorUserId, @action, 'user', @targetId, cast(@details as jsonb))
                        """;
                    audit.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    audit.Parameters.AddWithValue("@actorUserId", actorUserId);
                    audit.Parameters.AddWithValue("@action", AuditActions.UserUnlocked);
                    audit.Parameters.AddWithValue("@targetId", userId);
                    audit.Parameters.AddWithValue("@details", "{}");
                    await audit.ExecuteNonQueryAsync(ct);
                }

                return true;
            },
            cancellationToken);

    public static byte[] HashToken(string token) => SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token));
}
