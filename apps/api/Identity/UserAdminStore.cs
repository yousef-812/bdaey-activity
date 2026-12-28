using System.Security.Cryptography;
using System.Text.Json;
using Bdaey.Api.Tenancy;
using Microsoft.AspNetCore.Identity;
using Npgsql;

namespace Bdaey.Api.Identity;

/// <summary>How a user write ended.</summary>
public enum UserWriteOutcome
{
    /// <summary>The change was applied.</summary>
    Ok,

    /// <summary>No such user in this tenant. Also the answer for another tenant's id.</summary>
    NotFound,

    /// <summary>The change conflicts with the existing data, such as a duplicate email.</summary>
    Conflict,

    /// <summary>The change was refused by a rule, such as removing the last active owner.</summary>
    Rejected,
}

/// <summary>The result of a user write, including a temporary password when one was generated.</summary>
public sealed record UserWriteResult(
    UserWriteOutcome Outcome,
    UserRecord? User = null,
    string? TemporaryPassword = null,
    string? Message = null);

/// <summary>A user as the API returns it. Never carries the password hash.</summary>
public sealed record UserRecord(
    Guid Id,
    string Email,
    string? DisplayName,
    string Role,
    bool IsActive,
    bool MustChangePassword,
    DateTime CreatedAt);

/// <summary>One audit row as the API returns it.</summary>
public sealed record AuditRecord(
    Guid Id,
    Guid? ActorUserId,
    string Action,
    string TargetType,
    Guid? TargetId,
    JsonElement Details,
    DateTime CreatedAt);

/// <summary>
/// User administration and the audit trail.
///
/// Every write runs inside the request's own transaction (TenantDb hands it the ambient
/// connection on a write request), and writes its audit row in that same transaction
/// before the change itself: if the change fails, the row rolls back with it, so the
/// trail can never describe a change that did not happen, and a change can never happen
/// without one.
///
/// Nothing here takes a tenant id from the request: row level security and the request's
/// tenant context decide which rows exist, so another tenant's user id finds nothing.
/// </summary>
public sealed class UserAdminStore
{
    /// <summary>Short enough to type once, long enough not to be guessed.</summary>
    private const int TemporaryPasswordLength = 20;

    private readonly TenantSession _session;
    private readonly TenantDb _db;
    private readonly IPasswordHasher<User> _hasher;

    public UserAdminStore(TenantSession session, TenantDb db, IPasswordHasher<User> hasher)
    {
        _session = session;
        _db = db;
        _hasher = hasher;
    }

    public Task<List<UserRecord>> ListUsersAsync(int limit, int offset, CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    select id, email, display_name, role, is_active, must_change_password, created_at
                    from users
                    where tenant_id = @tenantId
                    order by email
                    limit @limit offset @offset
                    """;
                command.Parameters.AddWithValue("@tenantId", _session.TenantId);
                command.Parameters.AddWithValue("@limit", limit);
                command.Parameters.AddWithValue("@offset", offset);

                var users = new List<UserRecord>();
                await using var reader = await command.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    users.Add(ReadUser(reader));
                }

                return users;
            },
            cancellationToken);

    public Task<List<AuditRecord>> ListAuditAsync(int limit, int offset, CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    select id, actor_user_id, action, target_type, target_id, details::text, created_at
                    from audit_logs
                    where tenant_id = @tenantId
                    order by created_at desc, id
                    limit @limit offset @offset
                    """;
                command.Parameters.AddWithValue("@tenantId", _session.TenantId);
                command.Parameters.AddWithValue("@limit", limit);
                command.Parameters.AddWithValue("@offset", offset);

                var rows = new List<AuditRecord>();
                await using var reader = await command.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    rows.Add(new AuditRecord(
                        reader.GetGuid(0),
                        reader.IsDBNull(1) ? null : reader.GetGuid(1),
                        reader.GetString(2),
                        reader.GetString(3),
                        reader.IsDBNull(4) ? null : reader.GetGuid(4),
                        JsonSerializer.Deserialize<JsonElement>(reader.GetString(5)),
                        reader.GetDateTime(6)));
                }

                return rows;
            },
            cancellationToken);

    public Task<UserWriteResult> CreateUserAsync(
        string email,
        string? displayName,
        string role,
        string password,
        Guid actorUserId,
        CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                if (await EmailTakenAsync(connection, transaction, email, ct))
                {
                    return new UserWriteResult(
                        UserWriteOutcome.Conflict, Message: "a user with that email already exists");
                }

                var userId = Guid.NewGuid();
                var passwordHash = _hasher.HashPassword(
                    new User { Id = userId, Email = email, PasswordHash = string.Empty, Role = role },
                    password);

                await InsertAuditAsync(
                    connection, transaction, actorUserId, AuditActions.UserCreated, userId,
                    new { email, role, displayName }, ct);

                await using var insert = connection.CreateCommand();
                insert.Transaction = transaction;
                insert.CommandText = """
                    insert into users (tenant_id, id, email, display_name, password_hash, role,
                                       is_active, must_change_password)
                    values (@tenantId, @id, @email, @displayName, @passwordHash, @role, true, true)
                    returning id, email, display_name, role, is_active, must_change_password, created_at
                    """;
                insert.Parameters.AddWithValue("@tenantId", _session.TenantId);
                insert.Parameters.AddWithValue("@id", userId);
                insert.Parameters.AddWithValue("@email", email);
                insert.Parameters.AddWithValue("@displayName", (object?)displayName ?? DBNull.Value);
                insert.Parameters.AddWithValue("@passwordHash", passwordHash);
                insert.Parameters.AddWithValue("@role", role);

                await using var reader = await insert.ExecuteReaderAsync(ct);
                await reader.ReadAsync(ct);
                var created = ReadUser(reader);
                await reader.DisposeAsync();

                return new UserWriteResult(UserWriteOutcome.Ok, created);
            },
            cancellationToken);

    public Task<UserWriteResult> UpdateUserAsync(
        Guid targetUserId,
        string? displayName,
        string? role,
        bool? isActive,
        Guid actorUserId,
        CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                // Owner-count checks for this tenant are serialised by an advisory lock:
                // two concurrent demotions of two different owners would otherwise both
                // count two owners, both proceed, and leave the shop with none.
                await AcquireTenantLockAsync(connection, transaction, ct);

                var current = await SelectUserForUpdateAsync(connection, transaction, targetUserId, ct);
                if (current is null)
                {
                    return new UserWriteResult(UserWriteOutcome.NotFound);
                }

                var newRole = role ?? current.Role;
                var newIsActive = isActive ?? current.IsActive;
                var losesOwner = current.Role == Roles.Owner &&
                                 current.IsActive &&
                                 (newRole != Roles.Owner || !newIsActive);

                if (losesOwner && await CountOtherActiveOwnersAsync(connection, transaction, targetUserId, ct) == 0)
                {
                    return new UserWriteResult(
                        UserWriteOutcome.Rejected,
                        Message: "the last active owner cannot be removed or deactivated");
                }

                await InsertAuditAsync(
                    connection, transaction, actorUserId, AuditActions.UserUpdated, targetUserId,
                    new
                    {
                        before = new { role = current.Role, isActive = current.IsActive },
                        after = new { role = newRole, isActive = newIsActive, displayName = displayName ?? current.DisplayName },
                    },
                    ct);

                await using var update = connection.CreateCommand();
                update.Transaction = transaction;
                update.CommandText = """
                    update users
                    set display_name = coalesce(@displayName, display_name),
                        role = @role,
                        is_active = @isActive
                    where tenant_id = @tenantId and id = @id
                    returning id, email, display_name, role, is_active, must_change_password, created_at
                    """;
                update.Parameters.AddWithValue("@tenantId", _session.TenantId);
                update.Parameters.AddWithValue("@id", targetUserId);
                update.Parameters.AddWithValue("@displayName", (object?)displayName ?? DBNull.Value);
                update.Parameters.AddWithValue("@role", newRole);
                update.Parameters.AddWithValue("@isActive", newIsActive);

                await using var reader = await update.ExecuteReaderAsync(ct);
                await reader.ReadAsync(ct);
                var updated = ReadUser(reader);
                await reader.DisposeAsync();

                if (!newIsActive)
                {
                    // Deactivation ends access now, not when the cookie expires.
                    await DeleteSessionsAsync(connection, transaction, targetUserId, ct);
                    await InvalidateResetTokensAsync(connection, transaction, targetUserId, ct);
                }

                return new UserWriteResult(UserWriteOutcome.Ok, updated);
            },
            cancellationToken);

    /// <summary>
    /// An admin reset: a fresh temporary password the admin hands over, the account forced
    /// to change it, and every session the user had revoked.
    /// </summary>
    public Task<UserWriteResult> ResetPasswordAsync(
        Guid targetUserId,
        Guid actorUserId,
        CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                var current = await SelectUserForUpdateAsync(connection, transaction, targetUserId, ct);
                if (current is null)
                {
                    return new UserWriteResult(UserWriteOutcome.NotFound);
                }

                var temporaryPassword = CreateTemporaryPassword();
                var passwordHash = _hasher.HashPassword(
                    new User
                    {
                        Id = targetUserId,
                        Email = current.Email,
                        PasswordHash = string.Empty,
                        Role = current.Role,
                    },
                    temporaryPassword);

                await InsertAuditAsync(
                    connection, transaction, actorUserId, AuditActions.UserPasswordReset, targetUserId,
                    new { email = current.Email }, ct);

                // The row comes back as the update left it, not as it was read before it:
                // the response cannot say must_change_password is false while the reset
                // has just set it.
                UserRecord reset;
                await using (var update = connection.CreateCommand())
                {
                    update.Transaction = transaction;
                    update.CommandText = """
                        update users
                        set password_hash = @passwordHash,
                            must_change_password = true,
                            failed_login_count = 0,
                            locked_until = null
                        where tenant_id = @tenantId and id = @id
                        returning id, email, display_name, role, is_active, must_change_password, created_at
                        """;
                    update.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    update.Parameters.AddWithValue("@id", targetUserId);
                    update.Parameters.AddWithValue("@passwordHash", passwordHash);

                    await using var reader = await update.ExecuteReaderAsync(ct);
                    await reader.ReadAsync(ct);
                    reset = ReadUser(reader);
                }

                // A reset is how a compromised account is taken back: the sessions it had
                // must not outlive the old password.
                await DeleteSessionsAsync(connection, transaction, targetUserId, ct);
                await InvalidateResetTokensAsync(connection, transaction, targetUserId, ct);

                return new UserWriteResult(UserWriteOutcome.Ok, reset, temporaryPassword);
            },
            cancellationToken);

    public Task<UserWriteResult> ChangeOwnPasswordAsync(
        Guid userId,
        string currentPassword,
        string newPassword,
        string? currentSessionToken,
        CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                var current = await SelectUserForUpdateAsync(connection, transaction, userId, ct);
                if (current is null)
                {
                    return new UserWriteResult(UserWriteOutcome.NotFound);
                }

                var storedHash = await ReadPasswordHashAsync(connection, transaction, userId, ct);
                var user = new User
                {
                    Id = current.Id,
                    Email = current.Email,
                    PasswordHash = storedHash,
                    Role = current.Role,
                };

                if (_hasher.VerifyHashedPassword(user, storedHash, currentPassword)
                    == PasswordVerificationResult.Failed)
                {
                    // A failed attempt is recorded, and the row has to outlive the 400 that
                    // follows it: a stolen session guessing the current password leaves a
                    // trail the owner can count, instead of vanishing with the rollback.
                    _session.CommitOnClientError = true;
                    await InsertAuditAsync(
                        connection, transaction, userId, AuditActions.PasswordChangeFailed, userId,
                        new { email = current.Email }, ct);

                    return new UserWriteResult(
                        UserWriteOutcome.Rejected, Message: "the current password is not correct");
                }

                if (string.Equals(currentPassword, newPassword, StringComparison.Ordinal))
                {
                    return new UserWriteResult(
                        UserWriteOutcome.Rejected,
                        Message: "the new password must be different from the current one");
                }

                var passwordHash = _hasher.HashPassword(user, newPassword);

                await InsertAuditAsync(
                    connection, transaction, userId, AuditActions.PasswordChanged, userId,
                    new { email = current.Email }, ct);

                await using var update = connection.CreateCommand();
                update.Transaction = transaction;
                update.CommandText = """
                    update users
                    set password_hash = @passwordHash,
                        must_change_password = false,
                        failed_login_count = 0,
                        locked_until = null
                    where tenant_id = @tenantId and id = @id
                    """;
                update.Parameters.AddWithValue("@tenantId", _session.TenantId);
                update.Parameters.AddWithValue("@id", userId);
                update.Parameters.AddWithValue("@passwordHash", passwordHash);
                await update.ExecuteNonQueryAsync(ct);

                // Every other session dies with the old password. A cookie stolen before the
                // change is worthless afterwards; the session that made the change is the one
                // the person is sitting in front of, and it stays.
                await DeleteSessionsAsync(connection, transaction, userId, currentSessionToken, ct);
                await InvalidateResetTokensAsync(connection, transaction, userId, ct);

                return new UserWriteResult(UserWriteOutcome.Ok, current);
            },
            cancellationToken);

    /// <summary>
    /// A password nobody has to remember past one login: random, and without the
    /// lookalike characters people mistype when copying it off a screen.
    /// </summary>
    public static string CreateTemporaryPassword()
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789";
        var characters = new char[TemporaryPasswordLength];
        for (var index = 0; index < characters.Length; index++)
        {
            characters[index] = alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
        }

        return new string(characters);
    }

    private async Task InsertAuditAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid? actorUserId,
        string action,
        Guid? targetId,
        object details,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            insert into audit_logs (tenant_id, actor_user_id, action, target_type, target_id, details)
            values (@tenantId, @actorUserId, @action, @targetType, @targetId, cast(@details as jsonb))
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@actorUserId", (object?)actorUserId ?? DBNull.Value);
        command.Parameters.AddWithValue("@action", action);
        command.Parameters.AddWithValue("@targetType", AuditTargets.User);
        command.Parameters.AddWithValue("@targetId", (object?)targetId ?? DBNull.Value);
        command.Parameters.AddWithValue("@details", JsonSerializer.Serialize(details));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task<bool> EmailTakenAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string email,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "select count(*) from users where tenant_id = @tenantId and email = @email";
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@email", email);
        return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken)) > 0;
    }

    private async Task AcquireTenantLockAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        // Transaction-scoped and keyed on the tenant: it serialises the owner-count checks
        // of one tenant without needing UPDATE on tenants, which the app role does not
        // have, and without locking a row every request would contend on.
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "select pg_advisory_xact_lock(hashtextextended(@tenantId, 0))";
        command.Parameters.AddWithValue("@tenantId", _session.TenantId.ToString());
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task<UserRecord?> SelectUserForUpdateAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid userId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            select id, email, display_name, role, is_active, must_change_password, created_at
            from users
            where tenant_id = @tenantId and id = @id
            for update
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@id", userId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadUser(reader) : null;
    }

    private async Task<int> CountOtherActiveOwnersAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid excludedUserId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            select count(*)
            from users
            where tenant_id = @tenantId
              and role = @owner
              and is_active
              and id <> @excludedId
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@owner", Roles.Owner);
        command.Parameters.AddWithValue("@excludedId", excludedUserId);
        return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken));
    }

    private async Task<string> ReadPasswordHashAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid userId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "select password_hash from users where tenant_id = @tenantId and id = @id";
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@id", userId);

        var value = await command.ExecuteScalarAsync(cancellationToken);
        return value as string
            ?? throw new InvalidOperationException("The user disappeared while changing its password.");
    }

    /// <summary>
    /// Spends every reset link that user still has. A link is a way into the account, so it
    /// cannot outlive a password change, an admin reset or a deactivation: `used_at` is what
    /// the consume path checks, and the grant on the table is SELECT, INSERT and UPDATE (used_at).
    /// </summary>
    private async Task InvalidateResetTokensAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid userId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            update password_reset_tokens
            set used_at = now()
            where tenant_id = @tenantId and user_id = @id and used_at is null
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@id", userId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task DeleteSessionsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid userId,
        CancellationToken cancellationToken) =>
        await DeleteSessionsAsync(connection, transaction, userId, keepToken: null, cancellationToken);

    /// <summary>
    /// Deletes a user's sessions, keeping the one that holds <paramref name="keepToken"/> when
    /// there is one. The token is hashed the same way the session lookup hashes it, so the
    /// comparison is against what the table actually stores.
    /// </summary>
    private async Task DeleteSessionsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid userId,
        string? keepToken,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = keepToken is null
            ? "delete from sessions where tenant_id = @tenantId and user_id = @id"
            : "delete from sessions where tenant_id = @tenantId and user_id = @id and token_hash <> @keep";
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@id", userId);
        if (keepToken is not null)
        {
            command.Parameters.AddWithValue("@keep", SessionToken.Hash(keepToken));
        }

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static UserRecord ReadUser(NpgsqlDataReader reader) =>
        new(
            reader.GetGuid(0),
            reader.GetString(1),
            reader.IsDBNull(2) ? null : reader.GetString(2),
            reader.GetString(3),
            reader.GetBoolean(4),
            reader.GetBoolean(5),
            reader.GetDateTime(6));
}
