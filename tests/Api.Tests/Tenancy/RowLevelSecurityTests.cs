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
        var tables = await ReadTenantTablesAsync();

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

            var policies = await ReadPoliciesAsync(table.Name);
            var protecting = policies.Any(policy =>
                string.Equals(policy.Command, "ALL", StringComparison.Ordinal) &&
                policy.UsingExpression.Contains("app.tenant_id", StringComparison.Ordinal) &&
                policy.CheckExpression.Contains("app.tenant_id", StringComparison.Ordinal));

            if (!protecting)
            {
                problems.Add(
                    "no FOR ALL policy whose USING and WITH CHECK both reference app.tenant_id");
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
        var tables = await ReadTenantTablesAsync();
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

    /// <summary>
    /// Every ordinary table in schema public that has a tenant_id column.
    /// </summary>
    private async Task<List<TenantTable>> ReadTenantTablesAsync()
    {
        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();

        await using var cmd = conn.CreateCommand();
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

    private async Task<List<Policy>> ReadPoliciesAsync(string table)
    {
        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            select policyname, cmd, qual, with_check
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
                reader.IsDBNull(1) ? string.Empty : reader.GetString(1),
                reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                reader.IsDBNull(3) ? string.Empty : reader.GetString(3)));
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
        string UsingExpression,
        string CheckExpression);
}
