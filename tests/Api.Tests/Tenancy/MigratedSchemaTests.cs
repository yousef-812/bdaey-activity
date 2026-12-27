using Npgsql;
using Xunit;

namespace Bdaey.Api.Tests.Tenancy;

/// <summary>
/// Asserts the migrated database itself, not the fixture: the schema the tests
/// run against is the one the EF migration produced.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class MigratedSchemaTests
{
    private readonly TenancyFixture _fixture;

    public MigratedSchemaTests(TenancyFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task TenantSettings_Has_Row_Level_Security_Enabled_And_Forced()
    {
        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            select c.relrowsecurity, c.relforcerowsecurity
            from pg_class c
            join pg_namespace n on n.oid = c.relnamespace
            where n.nspname = 'public' and c.relname = 'tenant_settings'
            """;

        await using var reader = await cmd.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync(), "tenant_settings is missing from pg_class");
        Assert.True(reader.GetBoolean(0), "tenant_settings must have relrowsecurity = true");
        Assert.True(reader.GetBoolean(1), "tenant_settings must have relforcerowsecurity = true");
    }

    [Fact]
    public async Task TenantSettings_Isolation_Policy_Exists()
    {
        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            select qual, with_check
            from pg_policies
            where schemaname = 'public'
              and tablename = 'tenant_settings'
              and policyname = 'tenant_settings_isolation'
            """;

        await using var reader = await cmd.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync(), "policy tenant_settings_isolation is missing from pg_policies");

        var usingClause = reader.IsDBNull(0) ? string.Empty : reader.GetString(0);
        var withCheck = reader.IsDBNull(1) ? string.Empty : reader.GetString(1);
        Assert.Contains("app.tenant_id", usingClause, StringComparison.Ordinal);
        Assert.Contains("app.tenant_id", withCheck, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Domains_TenantId_Index_Exists()
    {
        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            select indexdef
            from pg_indexes
            where schemaname = 'public'
              and tablename = 'domains'
              and indexname = 'ix_domains_tenant_id'
            """;

        var indexDef = await cmd.ExecuteScalarAsync() as string;
        Assert.False(string.IsNullOrEmpty(indexDef), "ix_domains_tenant_id is missing from pg_indexes");
        Assert.Contains("tenant_id", indexDef!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task App_User_Cannot_Insert_Tenants()
    {
        await using var conn = new NpgsqlConnection(_fixture.AppConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "insert into tenants (name, status) values ('intruder', 'active')";

        var failure = await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());

        // 42501 = insufficient_privilege: the app user holds no INSERT on the
        // platform tables, and tenants is not the table row level security guards.
        Assert.Equal("42501", failure.SqlState);
    }

    [Fact]
    public async Task Tenant_Status_Rejects_Unimplemented_Values()
    {
        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        // The four statuses are the whole set: active, read_only, suspended and closed. A
        // value the platform cannot set is refused by the constraint, not silently stored.
        cmd.CommandText = "insert into tenants (name, status) values ('invalid status probe', 'free')";

        var failure = await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.CheckViolation, failure.SqlState);
        Assert.Equal("CK_tenants_status", failure.ConstraintName);
    }

    [Fact]
    public async Task Without_Tenant_Context_No_Settings_Are_Visible()
    {
        await using var conn = new NpgsqlConnection(_fixture.AppConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "select count(*) from tenant_settings";

        var count = Convert.ToInt32(await cmd.ExecuteScalarAsync());
        Assert.Equal(0, count);
    }
}
