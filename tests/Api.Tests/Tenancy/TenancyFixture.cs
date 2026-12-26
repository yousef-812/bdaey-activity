using Bdaey.Api.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Bdaey.Api.Tests.Tenancy;

/// <summary>
/// One PostgreSQL 17 container for the whole test run.
/// - Creates bdaey_owner (NOSUPERUSER NOBYPASSRLS) and bdaey_app (NOSUPERUSER NOBYPASSRLS).
/// - bdaey_owner runs migrations; bdaey_app serves requests (SELECT on tenants/domains only).
/// - tenant_settings has ENABLE + FORCE RLS: USING/WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid).
/// - Seeds Acme + Globex tenants + domains + settings as bdaey_owner.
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

    private const string RolesSql = """
        DO $$
        BEGIN
          IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'bdaey_owner') THEN
            CREATE ROLE bdaey_owner
              LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOBYPASSRLS NOREPLICATION
              PASSWORD 'bdaey_owner_test';
          END IF;
          IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'bdaey_app') THEN
            CREATE ROLE bdaey_app
              LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOBYPASSRLS NOREPLICATION
              PASSWORD 'bdaey_app_test';
          END IF;
        END $$;
        GRANT CREATE, USAGE ON SCHEMA public TO bdaey_owner;
        """;

    // Seed data only — no migration involvement. Run as bdaey_owner.
    private const string SeedSql = """
        INSERT INTO tenants (id, name, status) VALUES
          ('11111111-1111-1111-1111-111111111111', 'Acme', 'active'),
          ('22222222-2222-2222-2222-222222222222', 'Globex', 'active');
        """;

    private const string DomainsSql = """
        INSERT INTO domains (host, tenant_id) VALUES
          ('acme.test', '11111111-1111-1111-1111-111111111111'),
          ('globex.test', '22222222-2222-2222-2222-222222222222');
        """;

    private const string SettingsSql = """
        INSERT INTO tenant_settings (tenant_id, "key", "value") VALUES
          ('11111111-1111-1111-1111-111111111111', 'currency', '["EGP"]'),
          ('22222222-2222-2222-2222-222222222222', 'currency', '["USD"]')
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
            Password = "bdaey_app_test",
        };
        AppConnectionString = appBuilder.ConnectionString;

        var ownerBuilder = new NpgsqlConnectionStringBuilder(containerConnStr)
        {
            Username = "bdaey_owner",
            Password = "bdaey_owner_test",
        };
        OwnerConnectionString = ownerBuilder.ConnectionString;

        // ---- 1. Create roles as postgres superuser ----
        await using var rawConn = new NpgsqlConnection(containerConnStr);
        await rawConn.OpenAsync();
        await using var cmd = rawConn.CreateCommand();
        cmd.CommandText = RolesSql;
        await cmd.ExecuteNonQueryAsync();

        // ---- 2. Ensure tables exist (idempotent) as bdaey_owner ----
        await using var schemaConn = new NpgsqlConnection(OwnerConnectionString);
        await schemaConn.OpenAsync();
        await using var sCmd = schemaConn.CreateCommand();
        sCmd.CommandText = @"
            CREATE TABLE IF NOT EXISTS tenants (
                id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
                name VARCHAR(200) NOT NULL,
                status VARCHAR(50) NOT NULL,
                created_at TIMESTAMPTZ NOT NULL DEFAULT now()
            );
            CREATE TABLE IF NOT EXISTS domains (
                host VARCHAR(255) PRIMARY KEY,
                tenant_id UUID NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
                created_at TIMESTAMPTZ NOT NULL DEFAULT now()
            );
            CREATE TABLE IF NOT EXISTS tenant_settings (
                tenant_id UUID NOT NULL,
                key VARCHAR(100) NOT NULL,
                value JSONB NOT NULL,
                PRIMARY KEY (tenant_id, key),
                FOREIGN KEY (tenant_id) REFERENCES tenants(id) ON DELETE CASCADE
            );
        ";
        await sCmd.ExecuteNonQueryAsync();

        // ---- 3. Temporarily disable RLS, grant permissions, then re-enable RLS with policy
        await using var rlsControlConn = new NpgsqlConnection(OwnerConnectionString);
        await rlsControlConn.OpenAsync();
        await using var rlcCmd = rlsControlConn.CreateCommand();

        // Disable RLS temporarily so we can seed data
        rlcCmd.CommandText = "ALTER TABLE tenant_settings DISABLE ROW LEVEL SECURITY;";
        await rlcCmd.ExecuteNonQueryAsync();

        // Grant bdaey_app SELECT on tenants and domains only
        await using var grantConn = new NpgsqlConnection(OwnerConnectionString);
        await grantConn.OpenAsync();
        await using var gCmd = grantConn.CreateCommand();
        gCmd.CommandText = @"
            GRANT SELECT ON tenants TO bdaey_app;
            GRANT SELECT ON domains TO bdaey_app;
        ";
        await gCmd.ExecuteNonQueryAsync();

        // Seed data as bdaey_owner (RLS disabled so inserts succeed)
        await using var seedConn = new NpgsqlConnection(OwnerConnectionString);
        await seedConn.OpenAsync();
        await using var seedCmd = seedConn.CreateCommand();
        seedCmd.CommandText = SeedSql;
        await seedCmd.ExecuteNonQueryAsync();

        await using var seedCmd2 = seedConn.CreateCommand();
        seedCmd2.CommandText = DomainsSql;
        await seedCmd2.ExecuteNonQueryAsync();

        await using var seedCmd3 = seedConn.CreateCommand();
        seedCmd3.CommandText = SettingsSql;
        await seedCmd3.ExecuteNonQueryAsync();

        // Re-enable RLS with the policy
        await using var rlsEnableConn = new NpgsqlConnection(OwnerConnectionString);
        await rlsEnableConn.OpenAsync();
        await using var reCmd = rlsEnableConn.CreateCommand();
        reCmd.CommandText = @"
            ALTER TABLE tenant_settings ENABLE ROW LEVEL SECURITY;
            ALTER TABLE tenant_settings FORCE ROW LEVEL SECURITY;
            CREATE POLICY tenant_settings_isolation ON tenant_settings
              USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
              WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);
        ";
        await reCmd.ExecuteNonQueryAsync();

        // Grant bdaey_app DML on the tenant table. RLS (USING/WITH CHECK) is the
        // isolation boundary, so the app user must hold the privileges; the policy
        // then restricts every statement to the caller's own tenant rows. The
        // platform tables (tenants, domains) stay SELECT-only for bdaey_app.
        await using var rlsGrantConn = new NpgsqlConnection(OwnerConnectionString);
        await rlsGrantConn.OpenAsync();
        await using var rgCmd = rlsGrantConn.CreateCommand();
        rgCmd.CommandText = "GRANT SELECT, INSERT, UPDATE, DELETE ON tenant_settings TO bdaey_app;";
        await rgCmd.ExecuteNonQueryAsync();

        // Connection strings are injected via TenancyApiFactory.UseSetting,
        // not environment variables, to ensure they're available before Program.cs reads config.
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