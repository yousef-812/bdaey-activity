using Npgsql;
using Xunit;

namespace Bdaey.Api.Tests.Tenancy;

/// <summary>
/// The row level security contract, checked generically: the tenant tables are
/// enumerated from the PostgreSQL catalog, not from a hand-written list, so a new
/// table that carries tenant_id and forgets ENABLE/FORCE ROW LEVEL SECURITY,
/// NOT NULL or its policy fails here on its own, naming the table.
///
/// The exemption list below is checked in both directions: every table on it must
/// still exist and still carry tenant_id, and every enumerated table must be
/// either compliant or on the list.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class RowLevelSecurityTests
{
    private const string AppRole = "bdaey_app";

    // PostgreSQL 17's pg_policies deparse of the expression in InitialTenancy.
    private const string TenantPolicyExpression =
        "(tenant_id = (NULLIF(current_setting('app.tenant_id'::text, true), ''::text))::uuid)";

    /// <summary>
    /// Tables that carry tenant_id and are deliberately not under row level
    /// security, each with the reason it is safe. Adding an entry is a security
    /// decision, so the reason is part of the review.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> Exemptions =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["domains"] =
                "platform-level host lookup, read before the tenant is known; bdaey_app holds SELECT only",
        };

    private readonly TenancyFixture _fixture;

    public RowLevelSecurityTests(TenancyFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task Every_Tenant_Table_Is_Protected()
    {
        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await AssertTenantTableProtectionAsync(conn);
    }

    [Fact]
    public async Task Additional_Permissive_Policy_Is_Rejected()
    {
        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "create policy extra_permissive on public.tenant_settings for select using (true)";
        await cmd.ExecuteNonQueryAsync();

        // This is the same assertion as the schema test, on the same connection
        // so it can see the uncommitted test-only policy. Disposal rolls it back.
        var failure = await Assert.ThrowsAsync<Xunit.Sdk.TrueException>(
            () => AssertTenantTableProtectionAsync(conn, tx));
        Assert.Contains("tenant_settings: expected exactly one policy, found 2", failure.Message);
        await tx.RollbackAsync();
    }

    private static async Task AssertTenantTableProtectionAsync(
        NpgsqlConnection conn, NpgsqlTransaction? tx = null)
    {
        var tables = await ReadTenantTablesAsync(conn, tx);

        // The enumeration itself must work: an empty result would make this test
        // pass while checking nothing.
        Assert.NotEmpty(tables);

        var violations = new List<string>();
        foreach (var table in tables)
        {
            if (Exemptions.ContainsKey(table.Name))
            {
                continue;
            }

            var problems = new List<string>();

            if (!table.RowLevelSecurity)
            {
                problems.Add("relrowsecurity is false");
            }

            if (!table.ForceRowLevelSecurity)
            {
                problems.Add("relforcerowsecurity is false");
            }

            if (!table.TenantIdNotNull)
            {
                problems.Add("tenant_id is nullable");
            }

            if (string.Equals(table.Owner, AppRole, StringComparison.Ordinal))
            {
                problems.Add($"owned by {AppRole}, which would let the app disable the policy");
            }

            var policies = await ReadPoliciesAsync(conn, tx, table.Name);
            if (policies.Count != 1)
            {
                problems.Add($"expected exactly one policy, found {policies.Count}");
            }
            else
            {
                var policy = policies[0];
                if (policy.Command != "ALL" || policy.Permissiveness != "PERMISSIVE" ||
                    !(policy.Roles is ["public"] or [AppRole]) ||
                    policy.UsingExpression != TenantPolicyExpression || policy.CheckExpression != TenantPolicyExpression)
                {
                    problems.Add($"policy '{policy.Name}' must be a permissive FOR ALL policy for public " +
                        $"or {AppRole}, with the exact tenant isolation expression in USING and WITH CHECK");
                }
            }

            if (problems.Count > 0)
            {
                violations.Add($"  {table.Name}: {string.Join("; ", problems)}");
            }
        }

        Assert.True(
            violations.Count == 0,
            $"""
            {violations.Count} public table(s) carry tenant_id without the full protection.
            Fix the migration for each table, or add it to Exemptions with a reason:
            {string.Join(Environment.NewLine, violations)}
            """);
    }

    [Fact]
    public async Task Exemption_List_Is_Honest()
    {
        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        var tables = await ReadTenantTablesAsync(conn);
        var byName = tables.ToDictionary(table => table.Name, StringComparer.Ordinal);

        foreach (var (name, reason) in Exemptions)
        {
            Assert.False(
                string.IsNullOrWhiteSpace(reason),
                $"'{name}' is exempt without a reason; every exemption needs one.");

            Assert.True(
                byName.ContainsKey(name),
                $"'{name}' is on the exemption list but no longer exists in schema public " +
                "with a tenant_id column. Remove the stale entry.");
        }
    }

    [Fact]
    public async Task App_User_Cannot_Bypass_Row_Level_Security()
    {
        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "select rolsuper, rolbypassrls from pg_roles where rolname = $1";
        cmd.Parameters.AddWithValue(AppRole);

        await using var reader = await cmd.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync(), $"role '{AppRole}' is missing from pg_roles");
        Assert.False(reader.GetBoolean(0), $"{AppRole} must not be a superuser (rolsuper = false)");
        Assert.False(reader.GetBoolean(1), $"{AppRole} must not bypass RLS (rolbypassrls = false)");
    }

    [Fact]
    public async Task Domains_Is_Select_Only_For_The_App_Role()
    {
        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            select has_table_privilege($1, 'public.domains', 'SELECT'),
                   has_any_column_privilege($1, 'public.domains', 'INSERT, UPDATE, REFERENCES'),
                   has_table_privilege($1, 'public.domains', 'DELETE, TRUNCATE, TRIGGER, MAINTAIN')
            """;
        cmd.Parameters.AddWithValue(AppRole);
        await using var reader = await cmd.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.True(reader.GetBoolean(0), $"{AppRole} must be able to SELECT from domains.");
        Assert.False(reader.GetBoolean(1), $"{AppRole} must not have INSERT, UPDATE or REFERENCES on domains or its columns.");
        Assert.False(reader.GetBoolean(2), $"{AppRole} must not have DELETE, TRUNCATE, TRIGGER or MAINTAIN on domains.");
    }

    [Fact]
    public async Task App_Role_Does_Not_Own_Tables_Or_Belong_To_Any_Table_Owner()
    {
        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            select format('%I.%I (owner %I)', n.nspname, c.relname, pg_get_userbyid(c.relowner))
            from pg_class c
            join pg_namespace n on n.oid = c.relnamespace
            where c.relkind in ('r', 'p', 'f')
              and (c.relowner = $1::regrole or pg_has_role($1::regrole, c.relowner, 'MEMBER'))
            order by n.nspname, c.relname
            """;
        cmd.Parameters.AddWithValue(AppRole);
        var tables = new List<string>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            tables.Add(reader.GetString(0));
        }
        Assert.True(tables.Count == 0, $"{AppRole} owns or is a member of an owner of: {string.Join(", ", tables)}");
    }

    /// <summary>
    /// Every ordinary or partitioned table in schema public that has a tenant_id column.
    /// </summary>
    private static async Task<List<TenantTable>> ReadTenantTablesAsync(
        NpgsqlConnection conn, NpgsqlTransaction? tx = null)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            select c.relname,
                   c.relrowsecurity,
                   c.relforcerowsecurity,
                   a.attnotnull,
                   pg_get_userbyid(c.relowner) as owner
            from pg_class c
            join pg_namespace n on n.oid = c.relnamespace
            join pg_attribute a
              on a.attrelid = c.oid
             and a.attname = 'tenant_id'
             and a.attnum > 0
             and not a.attisdropped
            where n.nspname = 'public'
              and c.relkind in ('r', 'p')
            order by c.relname
            """;

        var tables = new List<TenantTable>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            tables.Add(new TenantTable(
                reader.GetString(0),
                reader.GetBoolean(1),
                reader.GetBoolean(2),
                reader.GetBoolean(3),
                reader.GetString(4)));
        }

        return tables;
    }

    private static async Task<List<Policy>> ReadPoliciesAsync(
        NpgsqlConnection conn, NpgsqlTransaction? tx, string table)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            select policyname, cmd, permissive, roles::text[], qual, with_check
            from pg_policies
            where schemaname = 'public' and tablename = $1
            """;
        cmd.Parameters.AddWithValue(table);

        var policies = new List<Policy>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            policies.Add(new Policy(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetFieldValue<string[]>(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetString(5)));
        }

        return policies;
    }

    private sealed record TenantTable(
        string Name,
        bool RowLevelSecurity,
        bool ForceRowLevelSecurity,
        bool TenantIdNotNull,
        string Owner);

    private sealed record Policy(
        string Name,
        string Command,
        string Permissiveness,
        string[] Roles,
        string? UsingExpression,
        string? CheckExpression);
}
