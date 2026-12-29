using Bdaey.Api.Identity;
using Bdaey.Api.Tenancy;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Bdaey.Api.Tests.Tenancy;

/// <summary>
/// One PostgreSQL 17 container for the whole test run.
/// - Creates bdaey_owner (NOSUPERUSER NOBYPASSRLS) and bdaey_app (NOSUPERUSER
///   NOBYPASSRLS) by running the real docker/postgres/init/01-roles.sh inside the
///   container, so the roles the tests exercise are the roles production creates.
/// - Applies the real EF migrations as bdaey_owner, so the migration is the only
///   source of the schema: tables, the domains index, RLS, the policy and the grants.
/// - Seeds Acme, Globex and Suspended Co tenants, their domains, their settings and
///   one user per login scenario, all with the same known password hashed here with
///   the real Identity hasher.
/// Everything the tests exercise runs as bdaey_app.
/// </summary>
public sealed class TenancyFixture : IAsyncLifetime
{
    public const string HostA = "acme.test";
    public const string HostB = "globex.test";

    /// <summary>Host of a tenant whose status is not active: every request is refused.</summary>
    public const string HostSuspended = "suspended.test";

    /// <summary>
    /// A tenant with exactly one owner, for the rules that protect the last one. Its own
    /// tenant, so a test that demotes or deactivates an owner cannot disturb Acme.
    /// </summary>
    public const string HostSolo = "solo.test";

    /// <summary>The password of every seeded user. Hashed by the fixture, never stored raw.</summary>
    public const string Password = "bdaey test password";

    /// <summary>A password no seeded user has.</summary>
    public const string WrongPassword = "not the password";

    public static readonly Guid TenantA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    public static readonly Guid TenantB = Guid.Parse("22222222-2222-2222-2222-222222222222");
    public static readonly Guid TenantSuspended = Guid.Parse("33333333-3333-3333-3333-333333333333");
    public static readonly Guid TenantSolo = Guid.Parse("44444444-4444-4444-4444-444444444444");

    // Seeded users, one per scenario, so a test can lock, deactivate or delete its own
    // user without disturbing another test.
    public static readonly Guid AcmeOwnerId = Guid.Parse("a0000000-0000-0000-0000-0000000000a1");
    public static readonly Guid AcmeInactiveId = Guid.Parse("a0000000-0000-0000-0000-0000000000a2");
    public static readonly Guid AcmeLockoutId = Guid.Parse("a0000000-0000-0000-0000-0000000000a3");
    public static readonly Guid AcmeParallelId = Guid.Parse("a0000000-0000-0000-0000-0000000000a4");
    public static readonly Guid AcmeRateLimitId = Guid.Parse("a0000000-0000-0000-0000-0000000000a5");
    public static readonly Guid AcmeDeactivateId = Guid.Parse("a0000000-0000-0000-0000-0000000000a6");
    public static readonly Guid AcmeCashierId = Guid.Parse("a0000000-0000-0000-0000-0000000000a7");
    public static readonly Guid AcmeOrdersId = Guid.Parse("a0000000-0000-0000-0000-0000000000a8");
    public static readonly Guid GlobexOwnerId = Guid.Parse("b0000000-0000-0000-0000-0000000000b1");
    public static readonly Guid SoloOwnerId = Guid.Parse("c0000000-0000-0000-0000-0000000000c1");
    public static readonly Guid SoloCashierId = Guid.Parse("c0000000-0000-0000-0000-0000000000c2");

    public const string AcmeOwnerEmail = "owner@acme.test";
    public const string AcmeInactiveEmail = "inactive@acme.test";
    public const string AcmeLockoutEmail = "lockout@acme.test";
    public const string AcmeParallelEmail = "parallel@acme.test";
    public const string AcmeRateLimitEmail = "ratelimit@acme.test";
    public const string AcmeDeactivateEmail = "deactivate@acme.test";
    public const string AcmeCashierEmail = "cashier@acme.test";
    public const string AcmeOrdersEmail = "orders@acme.test";
    public const string GlobexOwnerEmail = "owner@globex.test";
    public const string SoloOwnerEmail = "owner@solo.test";
    public const string SoloCashierEmail = "cashier@solo.test";

    /// <summary>A host with no tenant row at all.</summary>
    public const string HostUnknown = "unknown.test";

    private const string Database = "bdaey";
    private const string AdminPassword = "postgres";
    private const string OwnerPassword = "bdaey_owner_test";
    private const string AppPassword = "bdaey_app_test";

    /// <summary>
    /// The platform administration's role. The migration grants to it, so it has to
    /// exist before the migrations run, exactly as in production.
    /// </summary>
    private const string PlatformPassword = "bdaey_platform_test";

    /// <summary>
    /// The real role script, linked into the test output by the test project and
    /// copied into the container below: one source for the roles, not a copy that
    /// has to be kept in sync.
    /// </summary>
    private const string RolesScriptPath = "docker/postgres/init/01-roles.sh";

    // Seed data only. The schema comes from the migration.
    private const string SeedSql = """
        INSERT INTO tenants (id, name, status) VALUES
          ('11111111-1111-1111-1111-111111111111', 'Acme', 'active'),
          ('22222222-2222-2222-2222-222222222222', 'Globex', 'active'),
          ('33333333-3333-3333-3333-333333333333', 'Suspended Co', 'suspended'),
          ('44444444-4444-4444-4444-444444444444', 'Solo Co', 'active');

        INSERT INTO domains (host, tenant_id) VALUES
          ('acme.test', '11111111-1111-1111-1111-111111111111'),
          ('globex.test', '22222222-2222-2222-2222-222222222222'),
          ('suspended.test', '33333333-3333-3333-3333-333333333333'),
          ('solo.test', '44444444-4444-4444-4444-444444444444');

""";

    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder()
        .WithImage("postgres:17-alpine")
        .WithDatabase(Database)
        .WithUsername("postgres")
        .WithPassword(AdminPassword)
        .Build();

    /// <summary>
    /// Connection string pointing at the container's own database as the superuser. Only for what
    /// the application roles cannot do: creating a database, or reading a table under FORCE row
    /// level security without a tenant context.
    /// </summary>
    public string AdminConnectionString { get; private set; } = string.Empty;

    /// <summary>Connection string pointing to the app user (bdaey_app).</summary>
    public string AppConnectionString { get; private set; } = string.Empty;

    /// <summary>Connection string pointing to the owner user (bdaey_owner).</summary>
    public string OwnerConnectionString { get; private set; } = string.Empty;

    /// <summary>Connection string pointing to the platform user (bdaey_platform).</summary>
    public string PlatformConnectionString { get; private set; } = string.Empty;

    public async Task InitializeAsync()
    {
        await _container.StartAsync();

        // Build connection strings from the container's mapped port.
        var containerConnStr = _container.GetConnectionString();

        AdminConnectionString = containerConnStr;

        var appBuilder = new NpgsqlConnectionStringBuilder(containerConnStr)
        {
            Username = "bdaey_app",
            Password = AppPassword,
        };
        AppConnectionString = appBuilder.ConnectionString;

        var ownerBuilder = new NpgsqlConnectionStringBuilder(containerConnStr)
        {
            Username = "bdaey_owner",
            Password = OwnerPassword,
        };
        OwnerConnectionString = ownerBuilder.ConnectionString;

        var platformBuilder = new NpgsqlConnectionStringBuilder(containerConnStr)
        {
            Username = "bdaey_platform",
            Password = PlatformPassword,
        };
        PlatformConnectionString = platformBuilder.ConnectionString;

        // ---- 1. Roles: the real init script, run inside the container ----
        await CreateRolesAsync();

        // ---- 2. The schema: the committed migration, applied by the owner ----
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(OwnerConnectionString)
            .Options;

        await using (var context = new AppDbContext(options))
        {
            await context.Database.MigrateAsync();
        }

        // ---- 3. Seed ----
        await using (var seedConn = new NpgsqlConnection(OwnerConnectionString))
        {
            await seedConn.OpenAsync();
            await using var seedCmd = seedConn.CreateCommand();
            seedCmd.CommandText = SeedSql;
            await seedCmd.ExecuteNonQueryAsync();
        }

        // tenant_settings is under FORCE row level security, so even the owner
        // can only insert a row whose tenant_id matches app.tenant_id: set the
        // context inside the same transaction as the insert.
        await SeedSettingAsync(TenantA, "currency", """["EGP"]""");
        await SeedSettingAsync(TenantB, "currency", """["USD"]""");
        await SeedServiceGrantsAsync(TenantA);
        await SeedServiceGrantsAsync(TenantB);
        await SeedServiceGrantsAsync(TenantSuspended);
        await SeedServiceGrantsAsync(TenantSolo);

        // ---- 4. Users: one per login scenario, all with the same known password ----
        await SeedUserAsync(TenantA, AcmeOwnerId, AcmeOwnerEmail, "owner", isActive: true);
        await SeedUserAsync(TenantA, AcmeInactiveId, AcmeInactiveEmail, "cashier", isActive: false);
        await SeedUserAsync(TenantA, AcmeLockoutId, AcmeLockoutEmail, "cashier", isActive: true);
        await SeedUserAsync(TenantA, AcmeParallelId, AcmeParallelEmail, "cashier", isActive: true);
        await SeedUserAsync(TenantA, AcmeRateLimitId, AcmeRateLimitEmail, "cashier", isActive: true);
        await SeedUserAsync(TenantA, AcmeDeactivateId, AcmeDeactivateEmail, "cashier", isActive: true);
        await SeedUserAsync(TenantA, AcmeCashierId, AcmeCashierEmail, "cashier", isActive: true);
        await SeedUserAsync(TenantA, AcmeOrdersId, AcmeOrdersEmail, "orders", isActive: true);
        await SeedUserAsync(TenantB, GlobexOwnerId, GlobexOwnerEmail, "owner", isActive: true);
        await SeedUserAsync(TenantSolo, SoloOwnerId, SoloOwnerEmail, "owner", isActive: true);
        await SeedUserAsync(TenantSolo, SoloCashierId, SoloCashierEmail, "cashier", isActive: true);

        // Every shop has one branch, the same way tenant provisioning creates one: the
        // inventory station's tests need a branch that was not made by the test itself.
        await SeedMainBranchAsync(TenantA);
        await SeedMainBranchAsync(TenantB);
        await SeedMainBranchAsync(TenantSuspended);
        await SeedMainBranchAsync(TenantSolo);
    }

    /// <summary>
    /// Inserts one user with the real Identity hasher. users is under FORCE row level
    /// security, so the tenant context is set inside the same transaction as the insert.
    /// </summary>
    private async Task SeedMainBranchAsync(Guid tenantId)
    {
        await using var conn = new NpgsqlConnection(OwnerConnectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();

        await using (var setContext = conn.CreateCommand())
        {
            setContext.Transaction = tx;
            setContext.CommandText = "select set_config('app.tenant_id', @tid, true)";
            setContext.Parameters.AddWithValue("@tid", tenantId.ToString());
            await setContext.ExecuteNonQueryAsync();
        }

        await using (var insert = conn.CreateCommand())
        {
            insert.Transaction = tx;
            insert.CommandText = """
                insert into branches (tenant_id, name, is_active, is_online, safety_reserve)
                values (@tid, 'Main', true, true, 1)
                on conflict do nothing
                """;
            insert.Parameters.AddWithValue("@tid", tenantId);
            await insert.ExecuteNonQueryAsync();
        }

        await tx.CommitAsync();
    }

    private async Task SeedUserAsync(
        Guid tenantId, Guid userId, string email, string role, bool isActive)
    {
        // A display name only where a test reads one back; the column is nullable on
        // purpose, and the API has to cope with accounts that predate it.
        var hasher = new PasswordHasher<User>();
        var passwordHash = hasher.HashPassword(
            new User { Id = userId, Email = email, PasswordHash = string.Empty, Role = role },
            Password);

        await using var conn = new NpgsqlConnection(OwnerConnectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();

        await using (var setContext = conn.CreateCommand())
        {
            setContext.Transaction = tx;
            setContext.CommandText = "select set_config('app.tenant_id', @tid, true)";
            setContext.Parameters.AddWithValue("@tid", tenantId.ToString());
            await setContext.ExecuteNonQueryAsync();
        }

        await using (var insert = conn.CreateCommand())
        {
            insert.Transaction = tx;
            insert.CommandText = """
                insert into users (tenant_id, id, email, display_name, password_hash, role, is_active)
                values (@tid, @id, @email, @display, @hash, @role, @active)
                """;
            insert.Parameters.AddWithValue("@tid", tenantId);
            insert.Parameters.AddWithValue("@id", userId);
            insert.Parameters.AddWithValue("@email", email);
            insert.Parameters.AddWithValue("@display", email.Split('@')[0]);
            insert.Parameters.AddWithValue("@hash", passwordHash);
            insert.Parameters.AddWithValue("@role", role);
            insert.Parameters.AddWithValue("@active", isActive);
            await insert.ExecuteNonQueryAsync();
        }

        await tx.CommitAsync();
    }

    /// <summary>
    /// Copies docker/postgres/init/01-roles.sh into the container and runs it with
    /// bash, passing the two passwords this fixture uses. The roles therefore come
    /// from the real script, so the tests cannot drift from production.
    /// </summary>
    private async Task CreateRolesAsync()
    {
        var script = Path.Combine(AppContext.BaseDirectory, RolesScriptPath);
        if (!File.Exists(script))
        {
            throw new FileNotFoundException(
                $"The role script was not copied to the test output: {script}. " +
                "Check the linked content item in Bdaey.Api.Tests.csproj.",
                script);
        }

        // CopyAsync copies into a directory inside the container (creating it),
        // keeping the file name, so the script lands at /tmp/01-roles.sh.
        const string containerDirectory = "/tmp";
        const string containerScript = "/tmp/01-roles.sh";
        await _container.CopyAsync(script, containerDirectory);

        var result = await _container.ExecAsync(
        [
            "bash",
            "-c",
            $"BDAEY_OWNER_PASSWORD={OwnerPassword} BDAEY_APP_PASSWORD={AppPassword} " +
            $"BDAEY_PLATFORM_PASSWORD={PlatformPassword} " +
            $"POSTGRES_USER=postgres POSTGRES_DB={Database} bash {containerScript}",
        ]);

        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"01-roles.sh failed with exit code {result.ExitCode}. " +
                $"stdout: {result.Stdout} stderr: {result.Stderr}");
        }
    }

    /// <summary>
    /// Gives one shop every service, the way provisioning does: the grant the modules read and
    /// the entitlement the gate reads. Both tables are under FORCE row level security and the
    /// grant is per shop, so this cannot be one statement across tenants: the context is set
    /// inside the same transaction as the inserts.
    /// </summary>
    private async Task SeedServiceGrantsAsync(Guid tenantId)
    {
        await using var conn = new NpgsqlConnection(OwnerConnectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();

        await using (var setContext = conn.CreateCommand())
        {
            setContext.Transaction = tx;
            setContext.CommandText = "select set_config('app.tenant_id', @tid, true)";
            setContext.Parameters.AddWithValue("@tid", tenantId.ToString());
            await setContext.ExecuteNonQueryAsync();
        }

        await using (var grant = conn.CreateCommand())
        {
            grant.Transaction = tx;
            grant.CommandText = """
                insert into tenant_services (tenant_id, service_code, enabled, quota)
                select @tid, s.code, true, '{}'::jsonb from services s
                on conflict (tenant_id, service_code) do nothing
                """;
            grant.Parameters.AddWithValue("@tid", tenantId);
            await grant.ExecuteNonQueryAsync();
        }

        // The gate reads entitlements, not tenant_services, so provisioning has to write both
        // while the two exist. A grant with no period does not expire, which is what a fixture
        // wants: these shops are paid up for the length of the run.
        await using (var entitlements = conn.CreateCommand())
        {
            entitlements.Transaction = tx;
            entitlements.CommandText = """
                insert into entitlements (tenant_id, service_code, quantity, state)
                select @tid, s.code, 1, 'granted' from services s where s.code <> 'branches'
                on conflict (tenant_id, service_code) do nothing;

                insert into entitlements (tenant_id, service_code, quantity, state)
                values (@tid, 'base', 1, 'granted'), (@tid, 'branches', 50, 'granted')
                on conflict (tenant_id, service_code) do nothing;
                """;
            entitlements.Parameters.AddWithValue("@tid", tenantId);
            await entitlements.ExecuteNonQueryAsync();
        }

        await tx.CommitAsync();
    }

    private async Task SeedSettingAsync(Guid tenantId, string key, string json)
    {
        await using var conn = new NpgsqlConnection(OwnerConnectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();

        await using (var setContext = conn.CreateCommand())
        {
            setContext.Transaction = tx;
            setContext.CommandText = "select set_config('app.tenant_id', @tid, true)";
            setContext.Parameters.AddWithValue("@tid", tenantId.ToString());
            await setContext.ExecuteNonQueryAsync();
        }

        await using (var insert = conn.CreateCommand())
        {
            insert.Transaction = tx;
            insert.CommandText =
                "insert into tenant_settings (tenant_id, \"key\", \"value\") values (@tid, @key, cast(@value as jsonb))";
            insert.Parameters.AddWithValue("@tid", tenantId);
            insert.Parameters.AddWithValue("@key", key);
            insert.Parameters.AddWithValue("@value", json);
            await insert.ExecuteNonQueryAsync();
        }

        await tx.CommitAsync();
    }

    public async Task DisposeAsync() => await _container.DisposeAsync();
}

/// <summary>
/// All tenancy tests share one real PostgreSQL and run sequentially.
/// </summary>
[CollectionDefinition(Name)]
public sealed class TenancyCollection : ICollectionFixture<TenancyFixture>
{
    public const string Name = "Tenancy";
}

/// <summary>
/// Helper for tenancy tests — sets the Host header on the client.
/// </summary>
public static class TenancyTestHelpers
{
    public static void SetHostHeader(this HttpClient client, string host)
    {
        client.DefaultRequestHeaders.Host = host;
    }
}
