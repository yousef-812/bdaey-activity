using Bdaey.Api.Tenancy;
using Npgsql;

namespace Bdaey.Api.Identity;

/// <summary>
/// Every Identity read and write runs on the request's own connection inside its
/// tenant transaction: app.tenant_id is already set, row level security restricts
/// users and sessions to this tenant, and the write commits with the response. No
/// method here takes a tenant id from the request.
/// </summary>
public sealed class IdentityStore
{
    /// <summary>Five consecutive failures lock the account.</summary>
    public const int MaxFailedAttempts = 5;

    /// <summary>How long the fifth consecutive failure locks the account for.</summary>
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);

    /// <summary>Absolute session lifetime. There is no sliding renewal.</summary>
    public static readonly TimeSpan SessionLifetime = TimeSpan.FromDays(14);

    /// <summary>last_seen_at is refreshed at most this often.</summary>
    public static readonly TimeSpan LastSeenInterval = TimeSpan.FromMinutes(5);

    private readonly TenantSession _session;
    private readonly TenantDb _db;

    public IdentityStore(TenantSession session, TenantDb db)
    {
        _session = session;
        _db = db;
    }

    /// <summary>
    /// Reserves one login attempt before the password is hashed, and returns what the
    /// verification needs. Null means "no attempt may be made": the email is unknown,
    /// the user is inactive, or the account is locked, and the caller answers with the
    /// same 401 either way.
    ///
    /// The UPDATE is what makes parallel guessing safe. It takes the user row lock, so
    /// concurrent attempts for one account serialise here instead of racing the
    /// counter, and its WHERE clause re-checks the lock once the previous attempt
    /// commits: once the fifth consecutive failure has locked the account, a queued
    /// attempt matches no row and is never verified.
    ///
    /// The increment happens on the success path too and is undone by
    /// <see cref="RecordSuccessfulLoginAsync"/>, so the counter, the lock and the
    /// verification can never disagree.
    /// </summary>
    public async Task<LoginAttempt?> ReserveLoginAttemptAsync(string email, CancellationToken cancellationToken)
    {
        var (connection, transaction) = Open();

        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            update users
            set failed_login_count = case
                    -- An expired lock starts a fresh window: the counter goes back to
                    -- this one attempt, not to six, so a single wrong guess after the
                    -- lock lapses does not lock the account for another fifteen minutes.
                    when locked_until is not null and locked_until <= now() then 1
                    else failed_login_count + 1
                end,
                locked_until = case
                    when (case
                              when locked_until is not null and locked_until <= now() then 1
                              else failed_login_count + 1
                          end) >= @maxFailedAttempts then now() + @lockout
                    when locked_until <= now() then null
                    else locked_until
                end
            where tenant_id = @tenantId
              and email = @email
              and is_active
              and (locked_until is null or locked_until <= now())
            returning id, password_hash, role, failed_login_count
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@email", email);
        command.Parameters.AddWithValue("@maxFailedAttempts", MaxFailedAttempts);
        command.Parameters.AddWithValue("@lockout", LockoutDuration);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new LoginAttempt(reader.GetGuid(0), reader.GetString(1), reader.GetString(2), reader.GetInt32(3));
    }

    /// <summary>Clears the failure counter and the lock after a correct password.</summary>
    public async Task RecordSuccessfulLoginAsync(Guid userId, CancellationToken cancellationToken)
    {
        var (connection, transaction) = Open();

        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            update users
            set failed_login_count = 0,
                locked_until = null
            where tenant_id = @tenantId and id = @userId
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@userId", userId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>
    /// Replaces a hash that used older parameters (an iteration count bump, a format
    /// change) once the plaintext is available, which is what
    /// PasswordVerificationResult.SuccessRehashNeeded asks for.
    /// </summary>
    public async Task UpdatePasswordHashAsync(Guid userId, string passwordHash, CancellationToken cancellationToken)
    {
        var (connection, transaction) = Open();

        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            update users
            set password_hash = @passwordHash
            where tenant_id = @tenantId and id = @userId
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@userId", userId);
        command.Parameters.AddWithValue("@passwordHash", passwordHash);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>Stores a new session. Only the hash of the token is written.</summary>
    public async Task InsertSessionAsync(
        Guid userId,
        byte[] tokenHash,
        TimeSpan lifetime,
        System.Net.IPAddress? ip,
        string? userAgent,
        CancellationToken cancellationToken)
    {
        var (connection, transaction) = Open();

        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            insert into sessions (tenant_id, token_hash, user_id, created_at, last_seen_at, expires_at, ip, user_agent)
            values (@tenantId, @tokenHash, @userId, now(), now(), now() + @lifetime, @ip, @userAgent)
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@tokenHash", tokenHash);
        command.Parameters.AddWithValue("@userId", userId);
        command.Parameters.AddWithValue("@lifetime", lifetime);
        command.Parameters.AddWithValue("@ip", (object?)ip ?? DBNull.Value);
        // The column holds 300 characters; a longer agent is truncated rather than
        // refused, because a session must never fail to start over its header.
        command.Parameters.AddWithValue(
            "@userAgent",
            (object?)(userAgent is { Length: > 300 } ? userAgent[..300] : userAgent) ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>
    /// The session behind a cookie, or null. This is the one query that decides
    /// whether a request is authenticated, and every condition is part of it: the
    /// tenant (twice: the query and row level security), the token hash, the absolute
    /// expiry, and the user still being active.
    /// </summary>
    public Task<SessionUser?> FindSessionAsync(byte[] tokenHash, CancellationToken cancellationToken) =>
        // A read, so it runs in its own READ ONLY transaction and commits before the
        // request goes any further: nothing is held while the endpoint works.
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    select u.id, u.email, u.role, u.display_name, u.must_change_password, s.last_seen_at
                    from sessions s
                    join users u on u.tenant_id = s.tenant_id and u.id = s.user_id
                    where s.tenant_id = @tenantId
                      and s.token_hash = @tokenHash
                      and s.expires_at > now()
                      and u.is_active
                    """;
                command.Parameters.AddWithValue("@tenantId", _session.TenantId);
                command.Parameters.AddWithValue("@tokenHash", tokenHash);

                await using var reader = await command.ExecuteReaderAsync(ct);
                if (!await reader.ReadAsync(ct))
                {
                    return null;
                }

                return new SessionUser(
                    reader.GetGuid(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.IsDBNull(3) ? null : reader.GetString(3),
                    reader.GetBoolean(4),
                    reader.GetDateTime(5));
            },
            cancellationToken);

    /// <summary>
    /// Refreshes last_seen_at, but only when it is already older than the interval:
    /// the condition lives in the UPDATE, so a burst of requests costs one write, not
    /// one write each.
    /// </summary>
    public Task TouchSessionAsync(byte[] tokenHash, TimeSpan interval, CancellationToken cancellationToken) =>
        // A transaction of its own, never the request's. A request that is already writing
        // holds a transaction, and bookkeeping that joined it would take the whole request
        // down with it: one lock timeout here and the business write behind it answers
        // "current transaction is aborted". Its own transaction rolls back alone, and the
        // caller logs the miss and carries on.
        _db.InTenantWriteOfItsOwnAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
            update sessions s
            set last_seen_at = now()
            from (
                select tenant_id, token_hash
                from sessions
                where tenant_id = @tenantId
                  and token_hash = @tokenHash
                  and last_seen_at < now() - @interval
                -- Skip a row another request is already touching instead of queueing
                -- behind it: a slow request must not serialise the whole session, and
                -- the touch is bookkeeping, so missing one is harmless.
                for update skip locked
            ) as due
            where s.tenant_id = due.tenant_id
              and s.token_hash = due.token_hash
            """;
                command.Parameters.AddWithValue("@tenantId", _session.TenantId);
                command.Parameters.AddWithValue("@tokenHash", tokenHash);
                command.Parameters.AddWithValue("@interval", interval);
                await command.ExecuteNonQueryAsync(ct);
                return 0;
            },
            cancellationToken);

    /// <summary>
    /// Deletes this user's expired rows at login. Bounded to one user, so the table
    /// does not grow without limit on an account that logs in often, and so the
    /// cleanup can never turn into a long table scan on the login path.
    /// </summary>
    public async Task DeleteExpiredSessionsAsync(Guid userId, CancellationToken cancellationToken)
    {
        var (connection, transaction) = Open();

        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            delete from sessions
            where tenant_id = @tenantId
              and user_id = @userId
              and expires_at <= now()
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@userId", userId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>Ends one session. The row is the session: deleting it is the logout.</summary>
    public async Task DeleteSessionAsync(byte[] tokenHash, CancellationToken cancellationToken)
    {
        var (connection, transaction) = Open();

        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            delete from sessions
            where tenant_id = @tenantId and token_hash = @tokenHash
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@tokenHash", tokenHash);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private (NpgsqlConnection Connection, NpgsqlTransaction Transaction) Open()
    {
        var connection = _session.Connection;
        var transaction = _session.Transaction as NpgsqlTransaction;

        if (connection is null || transaction is null)
        {
            // Fail closed: without the tenant transaction there is no tenant context,
            // and row level security would return nothing at best.
            throw new InvalidOperationException(
                "The identity store needs the request's tenant session; none is attached.");
        }

        return (connection, transaction);
    }
}

/// <summary>What a reserved login attempt is allowed to verify.</summary>
public sealed record LoginAttempt(Guid UserId, string PasswordHash, string Role, int FailedLoginCount);

/// <summary>
/// The user a session belongs to, as the authentication handler needs it. LastSeenAt
/// comes back with the lookup so the handler can skip the bookkeeping write when the
/// value is already fresh, instead of writing on every request.
/// </summary>
public sealed record SessionUser(
    Guid UserId,
    string Email,
    string Role,
    string? DisplayName,
    bool MustChangePassword,
    DateTime LastSeenAt);
