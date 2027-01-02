using System.Text.RegularExpressions;
using Bdaey.Api.Identity;
using Microsoft.AspNetCore.Identity;
using Npgsql;

namespace Bdaey.Api.Platform;

/// <summary>A tenant as the platform API returns it.</summary>
public sealed record PlatformTenantRecord(
    Guid Id,
    string Name,
    string Status,
    DateTime CreatedAt,
    IReadOnlyList<string> Domains,
    int UserCount);

/// <summary>How a platform tenant write ended.</summary>
public enum PlatformWriteOutcome
{
    Ok,
    NotFound,
    Conflict,
    Rejected,
}

public sealed record PlatformWriteResult(
    PlatformWriteOutcome Outcome,
    PlatformTenantRecord? Tenant = null,
    string? TemporaryPassword = null,
    Guid? UserId = null,
    string? Message = null);

/// <summary>
/// Tenant provisioning from the platform side.
///
/// Every write runs in the request's own transaction, so a tenant, its first domain and
/// its first owner are created together or not at all, and the platform audit row
/// commits with them. Nothing here trusts an id from the body: the tenant id in the path
/// is the only thing that selects a row, and a missing row is a 404.
/// </summary>
public sealed class PlatformTenantStore
{
    /// <summary>
    /// Labels the platform reserves for itself, from CLAUDE.md. A client domain may not
    /// start with one, so nobody can be handed a host that looks like the product.
    /// </summary>
    private static readonly string[] ReservedLabels =
        ["www", "admin", "api", "demo", "store", "app", "mail", "support"];

    /// <summary>
    /// The zone our own hosts live under. A reserved label is allowed there and nowhere else:
    /// <c>demo.store.bdaey.com</c> is ours to use, <c>demo.example.com</c> belongs to a client
    /// and must still be refused, so nobody is handed a host that looks like the product.
    /// </summary>
    private const string OwnStoreZone = ".store.bdaey.com";

    private static readonly Regex LabelPattern = new("^[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?$", RegexOptions.Compiled);

    private const int MaxNameLength = 200;

    private readonly PlatformRequestSession _session;
    private readonly PlatformDb _db;
    private readonly PlatformStore _store;
    private readonly IPasswordHasher<User> _hasher;
    private readonly PlatformHostSettings _hostSettings;

    public PlatformTenantStore(
        PlatformRequestSession session,
        PlatformDb db,
        PlatformStore store,
        IPasswordHasher<User> hasher,
        PlatformHostSettings hostSettings)
    {
        _session = session;
        _db = db;
        _store = store;
        _hasher = hasher;
        _hostSettings = hostSettings;
    }

    public Task<List<PlatformTenantRecord>> ListAsync(int limit, int offset, CancellationToken cancellationToken) =>
        _db.ReadAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    select t.id, t.name, t.status, t.created_at,
                           coalesce((select array_agg(d.host order by d.host)
                                     from domains d where d.tenant_id = t.id), '{}')
                    from tenants t
                    order by t.created_at desc, t.id
                    limit @limit offset @offset
                    """;
                command.Parameters.AddWithValue("@limit", limit);
                command.Parameters.AddWithValue("@offset", offset);

                var tenants = new List<PlatformTenantRecord>();
                await using (var reader = await command.ExecuteReaderAsync(ct))
                {
                    while (await reader.ReadAsync(ct))
                    {
                        tenants.Add(ReadTenant(reader, userCount: 0));
                    }
                }

                // The counts are read after the reader is closed, one tenant at a time and
                // each inside its own scope, because the connection carries one context.
                for (var index = 0; index < tenants.Count; index++)
                {
                    var count = await CountUsersAsync(connection, transaction, tenants[index].Id, ct);
                    tenants[index] = tenants[index] with { UserCount = count };
                }

                return tenants;
            },
            cancellationToken);

    public Task<PlatformTenantRecord?> GetAsync(Guid tenantId, CancellationToken cancellationToken) =>
        _db.ReadAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    select t.id, t.name, t.status, t.created_at,
                           coalesce((select array_agg(d.host order by d.host)
                                     from domains d where d.tenant_id = t.id), '{}')
                    from tenants t
                    where t.id = @id
                    """;
                command.Parameters.AddWithValue("@id", tenantId);

                PlatformTenantRecord? record;
                await using (var reader = await command.ExecuteReaderAsync(ct))
                {
                    record = await reader.ReadAsync(ct) ? ReadTenant(reader, userCount: 0) : null;
                }

                return record is null
                    ? null
                    : record with { UserCount = await CountUsersAsync(connection, transaction, record.Id, ct) };
            },
            cancellationToken);

    /// <summary>
    /// Provisions a tenant, its first domain and its first owner in one transaction. The
    /// owner gets a temporary password, must change it on first sign-in, and is written
    /// to the tenant's own audit trail as well as the platform's.
    /// </summary>
    public Task<PlatformWriteResult> CreateAsync(
        string? name,
        string? status,
        string? host,
        string? ownerEmail,
        Guid adminId,
        CancellationToken cancellationToken) =>
        _db.WriteAsync(
            async (connection, transaction, ct) =>
            {
                var trimmedName = name?.Trim();
                if (string.IsNullOrEmpty(trimmedName) || trimmedName.Length > MaxNameLength)
                {
                    return new PlatformWriteResult(
                        PlatformWriteOutcome.Rejected,
                        Message: $"a name of up to {MaxNameLength} characters is required");
                }

                var normalizedStatus = string.IsNullOrWhiteSpace(status) ? "active" : status.Trim().ToLowerInvariant();
                if (normalizedStatus is not ("active" or "read_only" or "suspended"))
                {
                    return new PlatformWriteResult(
                        PlatformWriteOutcome.Rejected, Message: "status must be active, read_only or suspended");
                }

                var normalizedHost = NormalizeHost(host);
                if (normalizedHost.Error is not null)
                {
                    return new PlatformWriteResult(PlatformWriteOutcome.Rejected, Message: normalizedHost.Error);
                }

                var normalizedOwner = NormalizeEmail(ownerEmail);
                if (normalizedOwner is null)
                {
                    return new PlatformWriteResult(PlatformWriteOutcome.Rejected, Message: "a valid owner email is required");
                }

                if (await HostTakenAsync(connection, transaction, normalizedHost.Host!, ct))
                {
                    return new PlatformWriteResult(
                        PlatformWriteOutcome.Conflict, Message: "that host is already in use");
                }

                var tenantId = Guid.NewGuid();

                await using (var tenant = connection.CreateCommand())
                {
                    tenant.Transaction = transaction;
                    tenant.CommandText = """
                        insert into tenants (id, name, status) values (@id, @name, @status)
                        """;
                    tenant.Parameters.AddWithValue("@id", tenantId);
                    tenant.Parameters.AddWithValue("@name", trimmedName);
                    tenant.Parameters.AddWithValue("@status", normalizedStatus);
                    await tenant.ExecuteNonQueryAsync(ct);
                }

                await using (var domain = connection.CreateCommand())
                {
                    domain.Transaction = transaction;
                    domain.CommandText = "insert into domains (host, tenant_id) values (@host, @id)";
                    domain.Parameters.AddWithValue("@host", normalizedHost.Host!);
                    domain.Parameters.AddWithValue("@id", tenantId);
                    await domain.ExecuteNonQueryAsync(ct);
                }

                // users and audit_logs are tenant tables under FORCE row level security,
                // so the tenant context has to be set before the owner is written. It is
                // transaction-local and dies with the commit.
                await SetTenantContextAsync(connection, transaction, tenantId, ct);

                // A shop without a branch cannot hold stock, and every shop starts with one
                // place: "Main", the online branch. The platform role gets INSERT on
                // branches for exactly this row and nothing else.
                await using (var branch = connection.CreateCommand())
                {
                    branch.Transaction = transaction;
                    branch.CommandText = """
                        insert into branches (tenant_id, name, is_active, is_online, safety_reserve)
                        values (@tenantId, 'Main', true, true, 1)
                        """;
                    branch.Parameters.AddWithValue("@tenantId", tenantId);
                    await branch.ExecuteNonQueryAsync(ct);
                }

                // A new shop starts with every service the platform currently offers. From
                // here on, withdrawing one is an explicit row: the gate refuses whatever has
                // no enabled row, so nothing arrives by default after this point.
                await using (var services = connection.CreateCommand())
                {
                    services.Transaction = transaction;
                    services.CommandText = """
                        insert into tenant_services (tenant_id, service_code, enabled, quota)
                        select @tenantId, code, true, '{}'::jsonb from services where is_active
                        on conflict (tenant_id, service_code) do nothing
                        """;
                    services.Parameters.AddWithValue("@tenantId", tenantId);
                    await services.ExecuteNonQueryAsync(ct);
                }

                var (userId, temporaryPassword) = await InsertOwnerAsync(
                    connection, transaction, tenantId, normalizedOwner, ct);

                await _store.WriteAuditAsync(
                    PlatformAuditActions.TenantCreated,
                    adminId,
                    tenantId,
                    new { name = trimmedName, status = normalizedStatus, host = normalizedHost.Host, ownerEmail = normalizedOwner },
                    ct);

                return new PlatformWriteResult(
                    PlatformWriteOutcome.Ok,
                    await ReadAsync(connection, transaction, tenantId, ct),
                    temporaryPassword,
                    userId);
            },
            cancellationToken);

    public Task<PlatformWriteResult> UpdateAsync(
        Guid tenantId,
        string? name,
        string? status,
        Guid adminId,
        CancellationToken cancellationToken) =>
        _db.WriteAsync(
            async (connection, transaction, ct) =>
            {
                var current = await ReadAsync(connection, transaction, tenantId, ct);
                if (current is null)
                {
                    return new PlatformWriteResult(PlatformWriteOutcome.NotFound);
                }

                var newName = name?.Trim() ?? current.Name;
                if (string.IsNullOrEmpty(newName) || newName.Length > MaxNameLength)
                {
                    return new PlatformWriteResult(
                        PlatformWriteOutcome.Rejected, Message: $"a name of up to {MaxNameLength} characters is required");
                }

                var newStatus = status?.Trim().ToLowerInvariant() ?? current.Status;
                if (newStatus is not ("active" or "read_only" or "suspended"))
                {
                    return new PlatformWriteResult(
                        PlatformWriteOutcome.Rejected, Message: "status must be active, read_only or suspended");
                }

                if (name is null && status is null)
                {
                    return new PlatformWriteResult(PlatformWriteOutcome.Rejected, Message: "nothing to change");
                }

                await _store.WriteAuditAsync(
                    PlatformAuditActions.TenantUpdated,
                    adminId,
                    tenantId,
                    new
                    {
                        before = new { name = current.Name, status = current.Status },
                        after = new { name = newName, status = newStatus },
                    },
                    ct);

                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    update tenants set name = @name, status = @status where id = @id
                    """;
                command.Parameters.AddWithValue("@id", tenantId);
                command.Parameters.AddWithValue("@name", newName);
                command.Parameters.AddWithValue("@status", newStatus);
                await command.ExecuteNonQueryAsync(ct);

                return new PlatformWriteResult(
                    PlatformWriteOutcome.Ok, await ReadAsync(connection, transaction, tenantId, ct));
            },
            cancellationToken);

    public Task<PlatformWriteResult> AddDomainAsync(
        Guid tenantId,
        string? host,
        Guid adminId,
        CancellationToken cancellationToken) =>
        _db.WriteAsync(
            async (connection, transaction, ct) =>
            {
                var tenant = await ReadAsync(connection, transaction, tenantId, ct);
                if (tenant is null)
                {
                    return new PlatformWriteResult(PlatformWriteOutcome.NotFound);
                }

                var normalized = NormalizeHost(host);
                if (normalized.Error is not null)
                {
                    return new PlatformWriteResult(PlatformWriteOutcome.Rejected, Message: normalized.Error);
                }

                if (await HostTakenAsync(connection, transaction, normalized.Host!, ct))
                {
                    return new PlatformWriteResult(
                        PlatformWriteOutcome.Conflict, Message: "that host is already in use");
                }

                await _store.WriteAuditAsync(
                    PlatformAuditActions.TenantDomainAdded, adminId, tenantId, new { host = normalized.Host }, ct);

                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = "insert into domains (host, tenant_id) values (@host, @id)";
                command.Parameters.AddWithValue("@host", normalized.Host!);
                command.Parameters.AddWithValue("@id", tenantId);
                await command.ExecuteNonQueryAsync(ct);

                return new PlatformWriteResult(
                    PlatformWriteOutcome.Ok, await ReadAsync(connection, transaction, tenantId, ct));
            },
            cancellationToken);

    /// <summary>
    /// Removes one domain, never the last one: a tenant with no domain is unreachable,
    /// and suspending it is the way to take it offline.
    /// </summary>
    public Task<PlatformWriteResult> RemoveDomainAsync(
        Guid tenantId,
        string host,
        Guid adminId,
        CancellationToken cancellationToken) =>
        _db.WriteAsync(
            async (connection, transaction, ct) =>
            {
                // The tenant row is locked before its domains are read. Two removals of two
                // different domains would otherwise both see two domains and both proceed,
                // and the tenant would be left with none.
                await using (var lockTenant = connection.CreateCommand())
                {
                    lockTenant.Transaction = transaction;
                    lockTenant.CommandText = "select 1 from tenants where id = @id for update";
                    lockTenant.Parameters.AddWithValue("@id", tenantId);
                    if (await lockTenant.ExecuteScalarAsync(ct) is null)
                    {
                        return new PlatformWriteResult(PlatformWriteOutcome.NotFound);
                    }
                }

                var tenant = await ReadAsync(connection, transaction, tenantId, ct);
                if (tenant is null)
                {
                    return new PlatformWriteResult(PlatformWriteOutcome.NotFound);
                }

                var normalized = host.Trim().ToLowerInvariant();
                if (!tenant.Domains.Contains(normalized, StringComparer.Ordinal))
                {
                    return new PlatformWriteResult(PlatformWriteOutcome.NotFound);
                }

                if (tenant.Domains.Count <= 1)
                {
                    return new PlatformWriteResult(
                        PlatformWriteOutcome.Rejected,
                        Message: "a tenant cannot lose its last domain; suspend it instead");
                }

                await _store.WriteAuditAsync(
                    PlatformAuditActions.TenantDomainRemoved, adminId, tenantId, new { host = normalized }, ct);

                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = "delete from domains where host = @host and tenant_id = @id";
                command.Parameters.AddWithValue("@host", normalized);
                command.Parameters.AddWithValue("@id", tenantId);
                await command.ExecuteNonQueryAsync(ct);

                return new PlatformWriteResult(
                    PlatformWriteOutcome.Ok, await ReadAsync(connection, transaction, tenantId, ct));
            },
            cancellationToken);

    /// <summary>Adds another owner to an existing tenant, with the same temporary password rule.</summary>
    public Task<PlatformWriteResult> AddOwnerAsync(
        Guid tenantId,
        string? email,
        Guid adminId,
        CancellationToken cancellationToken) =>
        _db.WriteAsync(
            async (connection, transaction, ct) =>
            {
                var tenant = await ReadAsync(connection, transaction, tenantId, ct);
                if (tenant is null)
                {
                    return new PlatformWriteResult(PlatformWriteOutcome.NotFound);
                }

                var normalizedEmail = NormalizeEmail(email);
                if (normalizedEmail is null)
                {
                    return new PlatformWriteResult(PlatformWriteOutcome.Rejected, Message: "a valid email is required");
                }

                await SetTenantContextAsync(connection, transaction, tenantId, ct);

                await using (var exists = connection.CreateCommand())
                {
                    exists.Transaction = transaction;
                    exists.CommandText = "select count(*) from users where tenant_id = @id and email = @email";
                    exists.Parameters.AddWithValue("@id", tenantId);
                    exists.Parameters.AddWithValue("@email", normalizedEmail);
                    if (Convert.ToInt32(await exists.ExecuteScalarAsync(ct)) > 0)
                    {
                        return new PlatformWriteResult(
                            PlatformWriteOutcome.Conflict, Message: "a user with that email already exists");
                    }
                }

                var (userId, temporaryPassword) = await InsertOwnerAsync(
                    connection, transaction, tenantId, normalizedEmail, ct);

                await _store.WriteAuditAsync(
                    PlatformAuditActions.TenantOwnerCreated, adminId, tenantId, new { email = normalizedEmail }, ct);

                return new PlatformWriteResult(
                    PlatformWriteOutcome.Ok,
                    await ReadAsync(connection, transaction, tenantId, ct),
                    temporaryPassword,
                    userId);
            },
            cancellationToken);

    /// <summary>
    /// A reset link for one of a tenant's users, produced by a platform administrator.
    /// The token is written with the tenant's context set (row level security applies to
    /// this role exactly as it does to the app), any unused token that user had is
    /// voided, and the link carries the token in the fragment so it never reaches a
    /// server, a log or a referrer.
    /// </summary>
    public Task<(string Link, DateTime ExpiresAt)?> CreateResetLinkAsync(
        Guid tenantId,
        Guid userId,
        Guid adminId,
        CancellationToken cancellationToken) =>
        _db.WriteAsync(
            async (connection, transaction, ct) =>
            {
                // Two administrators can ask for a link for the same user at the same moment.
                // The partial unique index would refuse the second insert, so the two are
                // serialised here first, on the pair that identifies the user. An advisory
                // lock is what makes that possible for this role: FOR UPDATE on users needs
                // UPDATE privilege, and bdaey_platform has only SELECT and INSERT there.
                await using (var serialise = connection.CreateCommand())
                {
                    serialise.Transaction = transaction;
                    serialise.CommandText = "select pg_advisory_xact_lock(hashtextextended(@key, 0))";
                    serialise.Parameters.AddWithValue("@key", $"{tenantId}:{userId}");
                    await serialise.ExecuteNonQueryAsync(ct);
                }

                var tenant = await ReadAsync(connection, transaction, tenantId, ct);
                if (tenant is null || tenant.Domains.Count == 0)
                {
                    return ((string, DateTime)?)null;
                }

                await SetTenantContextAsync(connection, transaction, tenantId, ct);

                await using (var exists = connection.CreateCommand())
                {
                    exists.Transaction = transaction;
                    exists.CommandText =
                        "select count(*) from users where tenant_id = @tenantId and id = @id";
                    exists.Parameters.AddWithValue("@tenantId", tenantId);
                    exists.Parameters.AddWithValue("@id", userId);
                    if (Convert.ToInt32(await exists.ExecuteScalarAsync(ct)) == 0)
                    {
                        return ((string, DateTime)?)null;
                    }
                }

                await using (var void_ = connection.CreateCommand())
                {
                    void_.Transaction = transaction;
                    void_.CommandText = """
                        update password_reset_tokens
                        set used_at = now()
                        where tenant_id = @tenantId and user_id = @userId and used_at is null
                        """;
                    void_.Parameters.AddWithValue("@tenantId", tenantId);
                    void_.Parameters.AddWithValue("@userId", userId);
                    await void_.ExecuteNonQueryAsync(ct);
                }

                var token = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32))
                    .TrimEnd('=').Replace('+', '-').Replace('/', '_');
                var expiresAt = DateTime.UtcNow.Add(Identity.RecoveryStore.ResetTokenLifetime);

                await using (var insert = connection.CreateCommand())
                {
                    insert.Transaction = transaction;
                    insert.CommandText = """
                        insert into password_reset_tokens
                            (tenant_id, user_id, token_hash, created_by_platform, expires_at)
                        values (@tenantId, @userId, @hash, true, @expiresAt)
                        """;
                    insert.Parameters.AddWithValue("@tenantId", tenantId);
                    insert.Parameters.AddWithValue("@userId", userId);
                    insert.Parameters.AddWithValue("@hash", Identity.RecoveryStore.HashToken(token));
                    insert.Parameters.AddWithValue("@expiresAt", expiresAt);
                    await insert.ExecuteNonQueryAsync(ct);
                }

                await _store.WriteAuditAsync(
                    PlatformAuditActions.TenantUserResetLink,
                    adminId,
                    tenantId,
                    new { userId },
                    ct);

                return ($"https://{tenant.Domains[0]}/reset#token={token}", expiresAt);
            },
            cancellationToken);

    /// <summary>
    /// One owner row, with a temporary password and the change forced on first sign-in.
    /// It is written in the tenant's own audit trail too, so the shop sees who created
    /// the account.
    /// </summary>
    private async Task<(Guid UserId, string TemporaryPassword)> InsertOwnerAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid tenantId,
        string email,
        CancellationToken cancellationToken)
    {
        var userId = Guid.NewGuid();
        var temporaryPassword = UserAdminStore.CreateTemporaryPassword();
        var passwordHash = _hasher.HashPassword(
            new User { Id = userId, Email = email, PasswordHash = string.Empty, Role = Roles.Owner },
            temporaryPassword);

        await using (var audit = connection.CreateCommand())
        {
            audit.Transaction = transaction;
            audit.CommandText = """
                insert into audit_logs (tenant_id, actor_user_id, action, target_type, target_id, details)
                values (@tenantId, null, @action, 'user', @userId, cast(@details as jsonb))
                """;
            audit.Parameters.AddWithValue("@tenantId", tenantId);
            audit.Parameters.AddWithValue("@action", AuditActions.UserCreated);
            audit.Parameters.AddWithValue("@userId", userId);
            audit.Parameters.AddWithValue(
                "@details",
                System.Text.Json.JsonSerializer.Serialize(new { email, role = "owner", source = "platform" }));
            await audit.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var insert = connection.CreateCommand();
        insert.Transaction = transaction;
        insert.CommandText = """
            insert into users (tenant_id, id, email, password_hash, role, is_active, must_change_password)
            values (@tenantId, @id, @email, @hash, @role, true, true)
            """;
        insert.Parameters.AddWithValue("@tenantId", tenantId);
        insert.Parameters.AddWithValue("@id", userId);
        insert.Parameters.AddWithValue("@email", email);
        insert.Parameters.AddWithValue("@hash", passwordHash);
        insert.Parameters.AddWithValue("@role", Roles.Owner);
        await insert.ExecuteNonQueryAsync(cancellationToken);

        return (userId, temporaryPassword);
    }

    private static async Task SetTenantContextAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Guid tenantId, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "select set_config('app.tenant_id', @tenantId, true)";
        command.Parameters.AddWithValue("@tenantId", tenantId.ToString());
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<bool> HostTakenAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, string host, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "select count(*) from domains where host = @host";
        command.Parameters.AddWithValue("@host", host);
        return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken)) > 0;
    }

    private static async Task<PlatformTenantRecord?> ReadAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Guid tenantId, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            select t.id, t.name, t.status, t.created_at,
                   coalesce((select array_agg(d.host order by d.host)
                             from domains d where d.tenant_id = t.id), '{}')
            from tenants t
            where t.id = @id
            """;
        command.Parameters.AddWithValue("@id", tenantId);

        PlatformTenantRecord? record;
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            record = await reader.ReadAsync(cancellationToken) ? ReadTenant(reader, userCount: 0) : null;
        }

        return record is null
            ? null
            : record with { UserCount = await CountUsersAsync(connection, transaction, record.Id, cancellationToken) };
    }

    private static PlatformTenantRecord ReadTenant(NpgsqlDataReader reader, int userCount) =>
        new(
            reader.GetGuid(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetDateTime(3),
            reader.GetFieldValue<string[]>(4),
            userCount);

    /// <summary>
    /// How many users a tenant has, counted with that tenant's context set. users is
    /// under FORCE row level security, so a count without app.tenant_id is a count of
    /// nothing: every tenant would have reported zero.
    /// </summary>
    private static async Task<int> CountUsersAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid tenantId,
        CancellationToken cancellationToken)
    {
        await using (var scope = connection.CreateCommand())
        {
            scope.Transaction = transaction;
            scope.CommandText = "select set_config('app.tenant_id', @tenantId, true)";
            scope.Parameters.AddWithValue("@tenantId", tenantId.ToString());
            await scope.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var count = connection.CreateCommand();
        count.Transaction = transaction;
        count.CommandText = "select count(*) from users where tenant_id = @tenantId";
        count.Parameters.AddWithValue("@tenantId", tenantId);
        return Convert.ToInt32((long)(await count.ExecuteScalarAsync(cancellationToken))!);
    }

    /// <summary>
    /// A client host: lower-cased, DNS labels only, at least two labels, no reserved
    /// first label, and never the platform's own host.
    /// </summary>
    private (string? Host, string? Error) NormalizeHost(string? host)
    {
        var normalized = host?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(normalized))
        {
            return (null, "a host is required");
        }

        if (normalized.Length > 253)
        {
            return (null, "a host must be at most 253 characters");
        }

        if (string.Equals(normalized, _hostSettings.Host, StringComparison.Ordinal))
        {
            return (null, "that host belongs to the platform");
        }

        var labels = normalized.Split('.');
        if (labels.Length < 2)
        {
            return (null, "a host needs at least two labels");
        }

        if (labels.Any(label => !LabelPattern.IsMatch(label)))
        {
            return (null, "a host may contain only letters, digits and hyphens, one hyphen at a time");
        }

        if (!normalized.EndsWith(OwnStoreZone, StringComparison.Ordinal) &&
            ReservedLabels.Contains(labels[0], StringComparer.Ordinal))
        {
            return (null, $"'{labels[0]}' is reserved");
        }

        return (normalized, null);
    }

    private static string? NormalizeEmail(string? email)
    {
        var normalized = email?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(normalized) || normalized.Length > 254)
        {
            return null;
        }

        return normalized.Count(character => character == '@') == 1 &&
               !normalized.Contains(' ', StringComparison.Ordinal) &&
               !normalized.StartsWith('@') &&
               !normalized.EndsWith('@')
            ? normalized
            : null;
    }
}
