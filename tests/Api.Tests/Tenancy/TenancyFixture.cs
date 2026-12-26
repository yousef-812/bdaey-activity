using Bdaey.Api.Tenancy;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Bdaey.Api.Tests.Tenancy;

/// <summary>
/// One PostgreSQL 17 container for the whole test run.
/// - Creates bdaey_owner (NOSUPERUSER NOBYPASSRLS) and bdaey_app (NOSUPERUSER
///   NOBYPASSRLS), exactly as docker/postgres/init/01-roles.sh does.
/// - Applies the real EF migrations as bdaey_owner, so the migration is the only
///   source of the schema: tables, the domains index, RLS, the policy and the grants.
/// - Seeds Acme + Globex tenants, their domains and their settings.
/// Everything the tests exercise runs as bdaey_app.
/// </summary>
public sealed class TenancyFixture : IAsyncLifetime
{
    public const string HostA = "acme.test";
    public const string HostB = "globex.test";

    public static readonly Guid TenantA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    public static readonly Guid TenantB = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private const string Database = "bdaey";
    private const string AdminPassword = "postgres";
    private const string OwnerPassword = "bdaey_owner_test";
    private const string AppPassword = "bdaey_app_test";

    /// <summary>
    /// Mirror of docker/postgres/init/01-roles.sh: the same two roles with the
    /// same attributes, and CREATE/USAGE on schema public for the owner only.
    /// </summary>
    private static readonly string RolesSql = $"""
        CREATE ROLE bdaey_owner
          LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOBYPASSRLS NOREPLICATION
          PASSWORD '{OwnerPassword}';

        CREATE ROLE bdaey_app
          LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOBYPASSRLS NOREPLICATION
          PASSWORD '{AppPassword}';

        GRANT CREATE, USAGE ON SCHEMA public TO bdaey_owner;
        """;

    // Seed data only. The schema comes from the migration.
    private const string SeedSql = """
        INSERT INTO tenants (id, name, status) VALUES
          ('11111111-1111-1111-1111-111111111111', 'Acme', 'active'),
          ('22222222-2222-2222-2222-222222222222', 'Globex', 'active');

        INSERT INTO domains (host, tenant_id) VALUES
          ('acme.test', '11111111-1111-1111-1111-111111111111'),
          ('globex.test', '22222222-2222-2222-2222-222222222222');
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

        // ---- 1. Roles as the container's superuser (same statements as 01-roles.sh) ----
        await using (var adminConn = new NpgsqlConnection(containerConnStr))
        {
            await adminConn.OpenAsync();
            await using var rolesCmd = adminConn.CreateCommand();
            rolesCmd.CommandText = RolesSql;
            await rolesCmd.ExecuteNonQueryAsync();
        }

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
