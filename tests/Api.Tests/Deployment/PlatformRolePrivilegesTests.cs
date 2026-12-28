using Bdaey.Api.Tests.Tenancy;
using Npgsql;
using Xunit;

namespace Bdaey.Api.Tests.Deployment;

/// <summary>
/// What the platform role may touch, checked on a database built by the migrations.
///
/// The platform administration connects as its own role, and that role's privileges are
/// written by the migrations rather than by the application. A role that was created after
/// the migration that granted them gets nothing, and the only symptom is a 500 on the first
/// sign-in — on a deployment whose readiness probe, health endpoint and tests all pass. So
/// the privileges are asserted here, table by table, rather than trusted.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class PlatformRolePrivilegesTests : IClassFixture<TenancyFixture>
{
    private readonly TenancyFixture _fixture;

    public PlatformRolePrivilegesTests(TenancyFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task The_Platform_Role_Can_Read_And_Write_Its_Own_Tables()
    {
        // The platform administration cannot sign in without these, so they are the ones a
        // missing grant breaks first.
        await AssertPrivilegesAsync(
            ("platform_admins", "SELECT"),
            ("platform_admins", "INSERT"),
            ("platform_admins", "UPDATE"),
            ("platform_admins", "DELETE"),
            ("platform_sessions", "SELECT"),
            ("platform_sessions", "INSERT"),
            ("platform_sessions", "UPDATE"),
            ("platform_sessions", "DELETE"),
            ("platform_recovery_codes", "SELECT"),
            ("platform_recovery_codes", "INSERT"),
            ("platform_recovery_codes", "UPDATE"),
            ("platform_recovery_codes", "DELETE"));
    }

    [Fact]
    public async Task The_Platform_Role_Can_Provision_And_Bill()
    {
        await AssertPrivilegesAsync(
            ("tenants", "SELECT"),
            ("tenants", "INSERT"),
            ("tenants", "UPDATE"),
            ("domains", "DELETE"),
            ("users", "INSERT"),
            ("audit_logs", "INSERT"),
            ("services", "INSERT"),
            ("service_prices", "INSERT"),
            ("invoices", "INSERT"),
            ("invoices", "UPDATE"),
            ("payments", "INSERT"),
            ("entitlements", "INSERT"),
            ("entitlements", "UPDATE"),
            ("tenant_services", "INSERT"),
            ("billing_versions", "INSERT"),
            ("notifications", "INSERT"));
    }

    [Fact]
    public async Task The_Platform_Role_Stays_Out_Of_What_It_Does_Not_Own()
    {
        // The sales ledger is append only for the platform too: it may add a row and read
        // it, and the schema must not hand it the ability to rewrite history.
        await AssertNotGrantedAsync(("sales_ledger", "UPDATE"), ("platform_audit_logs", "UPDATE"));
    }

    [Fact]
    public async Task The_Platform_Role_Can_Take_An_Invoice_Number()
    {
        await using var connection = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "select has_sequence_privilege('bdaey_platform', 'invoice_number_seq', 'USAGE')";
        Assert.True((bool)(await command.ExecuteScalarAsync())!, "bdaey_platform cannot take an invoice number");
    }

    private async Task AssertPrivilegesAsync(params (string Table, string Privilege)[] expected)
    {
        var missing = new List<string>();

        await using var connection = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await connection.OpenAsync();

        foreach (var (table, privilege) in expected)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "select has_table_privilege('bdaey_platform', @table, @privilege)";
            command.Parameters.AddWithValue("@table", table);
            command.Parameters.AddWithValue("@privilege", privilege);

            if (!(bool)(await command.ExecuteScalarAsync())!)
            {
                missing.Add($"{privilege} on {table}");
            }
        }

        Assert.True(missing.Count == 0, "bdaey_platform is missing: " + string.Join(", ", missing));
    }

    private async Task AssertNotGrantedAsync(params (string Table, string Privilege)[] refused)
    {
        var granted = new List<string>();

        await using var connection = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await connection.OpenAsync();

        foreach (var (table, privilege) in refused)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "select has_table_privilege('bdaey_platform', @table, @privilege)";
            command.Parameters.AddWithValue("@table", table);
            command.Parameters.AddWithValue("@privilege", privilege);

            if ((bool)(await command.ExecuteScalarAsync())!)
            {
                granted.Add($"{privilege} on {table}");
            }
        }

        Assert.True(granted.Count == 0, "bdaey_platform should not have: " + string.Join(", ", granted));
    }
}
