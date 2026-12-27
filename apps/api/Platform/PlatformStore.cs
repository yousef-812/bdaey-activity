using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Npgsql;

namespace Bdaey.Api.Platform;

/// <summary>A platform session as the authentication handler needs it.</summary>
public sealed record PlatformSessionUser(Guid AdminId, string Email, bool MfaPassed, DateTime LastSeenAt);

/// <summary>What the password step needs about an administrator, before verification.</summary>
public sealed record PlatformLoginAttempt(Guid AdminId, string Email, string PasswordHash, bool TotpConfirmed);

/// <summary>The two-factor state of an administrator.</summary>
public sealed record PlatformTotpState(byte[]? SealedSecret, DateTime? ConfirmedAt, long? LastStep);

/// <summary>
/// The platform's own tables: administrators, their sessions, their recovery codes and
/// the platform audit trail.
///
/// Every write runs in the request's transaction (PlatformDb), so the change and its
/// audit row commit together or not at all. Nothing here takes an id from the request:
/// the session cookie decides who is asking.
/// </summary>
public sealed class PlatformStore
{
    /// <summary>Eight hours from creation, absolute. Activity never extends it.</summary>
    public static readonly TimeSpan SessionLifetime = TimeSpan.FromHours(8);

    /// <summary>How stale last_seen_at may be before a request refreshes it.</summary>
    public static readonly TimeSpan LastSeenInterval = TimeSpan.FromMinutes(5);

    private const int MaxFailedAttempts = 5;

    private static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);

    /// <summary>
    /// A hash of a value nobody knows, used to spend the same time on a login that must
    /// not reveal whether the account exists.
    /// </summary>
    private static readonly Lazy<string> TimingHash = new(() =>
        new PasswordHasher<PlatformAdmin>().HashPassword(
            new PlatformAdmin { Email = "timing@invalid", PasswordHash = string.Empty },
            Guid.NewGuid().ToString("N")));

    private readonly PlatformRequestSession _session;
    private readonly PlatformDb _db;
    private readonly IPasswordHasher<PlatformAdmin> _hasher;

    public PlatformStore(PlatformRequestSession session, PlatformDb db, IPasswordHasher<PlatformAdmin> hasher)
    {
        _session = session;
        _db = db;
        _hasher = hasher;
    }

    /// <summary>
    /// The live session behind a cookie, or null. A deactivated administrator matches
    /// nothing, so access is lost on the very next request.
    /// </summary>
    public Task<PlatformSessionUser?> FindSessionAsync(byte[] tokenHash, CancellationToken cancellationToken) =>
        _db.ReadAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    select a.id, a.email, s.mfa_passed, s.last_seen_at
                    from platform_sessions s
                    join platform_admins a on a.id = s.admin_id
                    where s.token_hash = @hash
                      and s.expires_at > now()
                      and a.is_active
                    """;
                command.Parameters.AddWithValue("@hash", tokenHash);

                await using var reader = await command.ExecuteReaderAsync(ct);
                if (!await reader.ReadAsync(ct))
                {
                    return null;
                }

                return new PlatformSessionUser(
                    reader.GetGuid(0), reader.GetString(1), reader.GetBoolean(2), reader.GetDateTime(3));
            },
            cancellationToken);

    /// <summary>Bookkeeping only: the session's last_seen_at, and only when it is due.</summary>
    public Task TouchSessionAsync(byte[] tokenHash, CancellationToken cancellationToken) =>
        _db.WriteAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    update platform_sessions
                    set last_seen_at = now()
                    where token_hash = @hash
                      and last_seen_at < now() - @interval
                    """;
                command.Parameters.AddWithValue("@hash", tokenHash);
                command.Parameters.AddWithValue("@interval", LastSeenInterval);
                return await command.ExecuteNonQueryAsync(ct);
            },
            cancellationToken);

    public Task CreateSessionAsync(
        Guid adminId,
        byte[] tokenHash,
        bool mfaPassed,
        CancellationToken cancellationToken) =>
        _db.WriteAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    insert into platform_sessions (token_hash, admin_id, mfa_passed, expires_at)
                    values (@hash, @adminId, @mfa, now() + @lifetime)
                    """;
                command.Parameters.AddWithValue("@hash", tokenHash);
                command.Parameters.AddWithValue("@adminId", adminId);
                command.Parameters.AddWithValue("@mfa", mfaPassed);
                command.Parameters.AddWithValue("@lifetime", SessionLifetime);
                return await command.ExecuteNonQueryAsync(ct);
            },
            cancellationToken);

    /// <summary>
    /// Ends one session. Called on logout and on the rotation that follows a successful
    /// TOTP step: the half-authenticated token stops existing rather than being upgraded
    /// in place, so a token that leaked before the second factor is worthless after it.
    /// </summary>
    public Task DeleteSessionAsync(byte[] tokenHash, CancellationToken cancellationToken) =>
        _db.WriteAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = "delete from platform_sessions where token_hash = @hash";
                command.Parameters.AddWithValue("@hash", tokenHash);
                return await command.ExecuteNonQueryAsync(ct);
            },
            cancellationToken);

    /// <summary>Ends every session an administrator has, e.g. after a recovery-code login.</summary>
    public Task DeleteSessionsForAdminAsync(Guid adminId, CancellationToken cancellationToken) =>
        _db.WriteAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = "delete from platform_sessions where admin_id = @adminId";
                command.Parameters.AddWithValue("@adminId", adminId);
                return await command.ExecuteNonQueryAsync(ct);
            },
            cancellationToken);

    /// <summary>
    /// Reserves one password attempt: the counter and the lock are updated before the
    /// hash is checked, so parallel attempts serialise on the row. Null means no attempt
    /// may be made (unknown email, inactive account, locked account).
    /// </summary>
    public Task<PlatformLoginAttempt?> ReserveLoginAttemptAsync(
        string email,
        CancellationToken cancellationToken) =>
        _db.WriteAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    update platform_admins
                    set failed_login_count = case
                            when locked_until is not null and locked_until <= now() then 1
                            else failed_login_count + 1
                        end,
                        locked_until = case
                            when (case
                                      when locked_until is not null and locked_until <= now() then 1
                                      else failed_login_count + 1
                                  end) >= @max then now() + @lockout
                            when locked_until <= now() then null
                            else locked_until
                        end
                    where email = @email
                      and is_active
                      and (locked_until is null or locked_until <= now())
                    returning id, email, password_hash, totp_confirmed_at is not null
                    """;
                command.Parameters.AddWithValue("@email", email);
                command.Parameters.AddWithValue("@max", MaxFailedAttempts);
                command.Parameters.AddWithValue("@lockout", LockoutDuration);

                await using var reader = await command.ExecuteReaderAsync(ct);
                if (!await reader.ReadAsync(ct))
                {
                    return null;
                }

                return new PlatformLoginAttempt(
                    reader.GetGuid(0), reader.GetString(1), reader.GetString(2), reader.GetBoolean(3));
            },
            cancellationToken);

    /// <summary>Clears the failure counter and the lock after a correct password.</summary>
    public Task RecordSuccessfulPasswordAsync(Guid adminId, CancellationToken cancellationToken) =>
        _db.WriteAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    update platform_admins
                    set failed_login_count = 0, locked_until = null
                    where id = @adminId
                    """;
                command.Parameters.AddWithValue("@adminId", adminId);
                return await command.ExecuteNonQueryAsync(ct);
            },
            cancellationToken);

    /// <summary>
    /// Takes one attempt from the second step's own budget, before the code is checked.
    ///
    /// The attempt is reserved by the same statement that decides whether there is one
    /// left, so parallel guesses cannot all pass a check that only reads: the first to
    /// arrive takes the last attempt and the rest find the counter at the limit. A correct
    /// password does not give this counter back - only a correct code does - which is what
    /// stops "four guesses, log in again" from never locking.
    /// </summary>
    public Task<bool> ReserveTotpAttemptAsync(Guid adminId, CancellationToken cancellationToken) =>
        _db.WriteAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    update platform_admins
                    set totp_failed_count = totp_failed_count + 1,
                        totp_locked_until = case
                            when totp_failed_count + 1 >= @max then now() + @lockout
                            else totp_locked_until
                        end
                    where id = @adminId
                      and (totp_locked_until is null or totp_locked_until <= now())
                      and totp_failed_count < @max
                    returning totp_failed_count
                    """;
                command.Parameters.AddWithValue("@adminId", adminId);
                command.Parameters.AddWithValue("@max", MaxFailedAttempts);
                command.Parameters.AddWithValue("@lockout", LockoutDuration);
                return await command.ExecuteScalarAsync(ct) is not null;
            },
            cancellationToken);

    /// <summary>The second step succeeded: the code budget starts again.</summary>
    public Task RecordMfaSuccessAsync(Guid adminId, CancellationToken cancellationToken) =>
        _db.WriteAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    update platform_admins
                    set totp_failed_count = 0, totp_locked_until = null
                    where id = @adminId
                    """;
                command.Parameters.AddWithValue("@adminId", adminId);
                return await command.ExecuteNonQueryAsync(ct);
            },
            cancellationToken);

    /// <summary>True while the second step is locked out.</summary>
    public Task<bool> IsTotpLockedAsync(Guid adminId, CancellationToken cancellationToken) =>
        _db.ReadAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText =
                    "select totp_locked_until is not null and totp_locked_until > now() " +
                    "from platform_admins where id = @adminId";
                command.Parameters.AddWithValue("@adminId", adminId);
                var value = await command.ExecuteScalarAsync(ct);
                return value is true;
            },
            cancellationToken);

    /// <summary>
    /// True while the account is locked out. The second step checks this too: a lockout
    /// that only stopped the password step would leave the six-digit code as the cheapest
    /// thing to guess.
    /// </summary>
    public Task<bool> IsLockedAsync(Guid adminId, CancellationToken cancellationToken) =>
        _db.ReadAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText =
                    "select locked_until is not null and locked_until > now() " +
                    "from platform_admins where id = @adminId";
                command.Parameters.AddWithValue("@adminId", adminId);
                var value = await command.ExecuteScalarAsync(ct);
                return value is true;
            },
            cancellationToken);

    public Task<PlatformTotpState?> ReadTotpStateAsync(Guid adminId, CancellationToken cancellationToken) =>
        _db.ReadAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    select totp_secret, totp_confirmed_at, last_totp_step
                    from platform_admins
                    where id = @adminId
                    """;
                command.Parameters.AddWithValue("@adminId", adminId);

                await using var reader = await command.ExecuteReaderAsync(ct);
                if (!await reader.ReadAsync(ct))
                {
                    return null;
                }

                return new PlatformTotpState(
                    reader.IsDBNull(0) ? null : (byte[])reader[0],
                    reader.IsDBNull(1) ? null : reader.GetDateTime(1),
                    reader.IsDBNull(2) ? null : reader.GetInt64(2));
            },
            cancellationToken);

    /// <summary>
    /// Stores a new, unconfirmed secret, and only while the account has no confirmed second
    /// factor. An account that is already enrolled cannot be re-enrolled by whoever holds
    /// its password: setup then confirm would otherwise hand out a fresh secret, a fresh
    /// confirmation and ten new recovery codes, which is the whole of two-factor defeated by
    /// a password. Returns false when the account is already enrolled.
    /// </summary>
    public Task<bool> SetPendingSecretAsync(Guid adminId, byte[] sealedSecret, CancellationToken cancellationToken) =>
        _db.WriteAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    update platform_admins
                    set totp_secret = @secret,
                        totp_confirmed_at = null,
                        last_totp_step = null
                    where id = @adminId
                      and totp_confirmed_at is null
                    """;
                command.Parameters.AddWithValue("@adminId", adminId);
                command.Parameters.AddWithValue("@secret", sealedSecret);
                return await command.ExecuteNonQueryAsync(ct) == 1;
            },
            cancellationToken);

    /// <summary>
    /// Confirms the second factor with the step of the code that proved it, so that same
    /// code cannot then be used to sign in.
    /// </summary>
    public Task<bool> ConfirmTotpAsync(Guid adminId, long step, CancellationToken cancellationToken) =>
        _db.WriteAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    update platform_admins
                    set totp_confirmed_at = now(),
                        last_totp_step = @step
                    where id = @adminId
                      and totp_secret is not null
                      and totp_confirmed_at is null
                    """;
                command.Parameters.AddWithValue("@adminId", adminId);
                command.Parameters.AddWithValue("@step", step);
                return await command.ExecuteNonQueryAsync(ct) == 1;
            },
            cancellationToken);

    /// <summary>
    /// Consumes a step. One conditional UPDATE is the whole replay defence: of two
    /// requests presenting the same code, exactly one matches and the other updates no
    /// row, whatever order they arrive in.
    /// </summary>
    public Task<bool> ConsumeStepAsync(Guid adminId, long step, CancellationToken cancellationToken) =>
        _db.WriteAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    update platform_admins
                    set last_totp_step = @step
                    where id = @adminId
                      and (last_totp_step is null or last_totp_step < @step)
                    """;
                command.Parameters.AddWithValue("@adminId", adminId);
                command.Parameters.AddWithValue("@step", step);
                return await command.ExecuteNonQueryAsync(ct) == 1;
            },
            cancellationToken);

    /// <summary>Replaces every recovery code an administrator has.</summary>
    public Task ReplaceRecoveryCodesAsync(
        Guid adminId,
        IReadOnlyList<byte[]> codeHashes,
        CancellationToken cancellationToken) =>
        _db.WriteAsync(
            async (connection, transaction, ct) =>
            {
                await using (var delete = connection.CreateCommand())
                {
                    delete.Transaction = transaction;
                    delete.CommandText = "delete from platform_recovery_codes where admin_id = @adminId";
                    delete.Parameters.AddWithValue("@adminId", adminId);
                    await delete.ExecuteNonQueryAsync(ct);
                }

                foreach (var hash in codeHashes)
                {
                    await using var insert = connection.CreateCommand();
                    insert.Transaction = transaction;
                    insert.CommandText = """
                        insert into platform_recovery_codes (admin_id, code_hash)
                        values (@adminId, @hash)
                        """;
                    insert.Parameters.AddWithValue("@adminId", adminId);
                    insert.Parameters.AddWithValue("@hash", hash);
                    await insert.ExecuteNonQueryAsync(ct);
                }

                return codeHashes.Count;
            },
            cancellationToken);

    /// <summary>
    /// Uses one recovery code. The conditional UPDATE is what makes it single use even
    /// when two requests present the same code at once.
    /// </summary>
    public Task<bool> ConsumeRecoveryCodeAsync(
        Guid adminId,
        byte[] codeHash,
        CancellationToken cancellationToken) =>
        _db.WriteAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    update platform_recovery_codes
                    set used_at = now()
                    where admin_id = @adminId
                      and code_hash = @hash
                      and used_at is null
                    """;
                command.Parameters.AddWithValue("@adminId", adminId);
                command.Parameters.AddWithValue("@hash", codeHash);
                return await command.ExecuteNonQueryAsync(ct) == 1;
            },
            cancellationToken);

    /// <summary>
    /// One audit row, written in the request's transaction with the change it describes.
    /// The details never carry a password, a hash or a token.
    /// </summary>
    public Task WriteAuditAsync(
        string action,
        Guid? adminId,
        Guid? subjectTenantId,
        object details,
        CancellationToken cancellationToken) =>
        _db.WriteAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    insert into platform_audit_logs (admin_id, action, subject_tenant_id, details)
                    values (@adminId, @action, @subjectTenantId, cast(@details as jsonb))
                    """;
                command.Parameters.AddWithValue("@adminId", (object?)adminId ?? DBNull.Value);
                command.Parameters.AddWithValue("@action", action);
                command.Parameters.AddWithValue("@subjectTenantId", (object?)subjectTenantId ?? DBNull.Value);
                command.Parameters.AddWithValue("@details", JsonSerializer.Serialize(details));
                return await command.ExecuteNonQueryAsync(ct);
            },
            cancellationToken);

    /// <summary>
    /// Hashes a recovery code. The codes are high-entropy and short-lived, so a plain
    /// SHA-256 is the right tool here: there is nothing to slow down against a guess.
    /// </summary>
    public static byte[] HashRecoveryCode(string code) =>
        SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(code.Trim().ToUpperInvariant()));

    /// <summary>
    /// Ten codes, 10 characters each from an alphabet without lookalikes, shown once.
    /// </summary>
    public static IReadOnlyList<string> CreateRecoveryCodes()
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        var codes = new List<string>(10);
        for (var index = 0; index < 10; index++)
        {
            var characters = new char[10];
            for (var position = 0; position < characters.Length; position++)
            {
                characters[position] = alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
            }

            codes.Add(new string(characters));
        }

        return codes;
    }

    /// <summary>
    /// Runs one verification for a request that must not reveal whether the account
    /// exists: the same work a real verification does, so the timing matches.
    /// </summary>
    public static void SpendVerificationTime(string password) =>
        new PasswordHasher<PlatformAdmin>().VerifyHashedPassword(
            new PlatformAdmin { Email = "timing@invalid", PasswordHash = string.Empty },
            TimingHash.Value,
            password);

    /// <summary>
    /// Opt in to committing a 4xx that still wrote something which must survive: the
    /// failed-login counter behind a 401, exactly as the tenant login does.
    /// </summary>
    public void CommitOnClientError() => _session.CommitOnClientError = true;

    /// <summary>The hasher, exposed so the CLI can hash a new administrator's password.</summary>
    public IPasswordHasher<PlatformAdmin> Hasher => _hasher;
}
