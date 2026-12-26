using Bdaey.Api.Tenancy;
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
/// - Seeds Acme, Globex and Suspended Co tenants, their domains and their settings.
/// Everything the tests exercise runs as bdaey_app.
/// </summary>
public sealed class TenancyFixture : IAsyncLifetime
{
    public const string HostA = "acme.test";
    public const string HostB = "globex.test";

    /// <summary>Host of a tenant whose status is not active: every request is refused.</summary>
    public const string HostSuspended = "suspended.test";

    public static readonly Guid TenantA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    public static readonly Guid TenantB = Guid.Parse("22222222-2222-2222-2222-222222222222");
    public static readonly Guid TenantSuspended = Guid.Parse("33333333-3333-3333-3333-333333333333");

    private const string Database = "bdaey";
    private const string AdminPassword = "postgres";
    private const string OwnerPassword = "bdaey_owner_test";
    private const string AppPassword = "bdaey_app_test";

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
          ('33333333-3333-3333-3333-333333333333', 'Suspended Co', 'suspended');

        INSERT INTO domains (host, tenant_id) VALUES
          ('acme.test', '11111111-1111-1111-1111-111111111111'),
          ('globex.test', '22222222-2222-2222-2222-222222222222'),
          ('suspended.test', '33333333-3333-3333-3333-333333333333');
        """;

    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder()
        .WithImage("postgres:17-alpine")
        .WithDatabase(Database)
        .WithUsername("postgres")
        .WithPassword(AdminPassword)
        .Build();

    /// <summary>Connection string pointing to the app user (bdaey_app).</summary>
    public string AppConnectionString { get; private set; } = string.Empty;

    /// <summary>Connection string pointing to the owner user (bdaey_owner).</summary>
    public string OwnerConnectionString { get; private set; } = string.Empty;

    public async Task InitializeAsync()
    {
        await _container.StartAsync();

        // Build connection strings from the container's mapped port.
        var containerConnStr = _container.GetConnectionString();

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
            $"POSTGRES_USER=postgres POSTGRES_DB={Database} bash {containerScript}",
        ]);

        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"01-roles.sh failed with exit code {result.ExitCode}. " +
                $"stdout: {result.Stdout} stderr: {result.Stderr}");
        }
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
