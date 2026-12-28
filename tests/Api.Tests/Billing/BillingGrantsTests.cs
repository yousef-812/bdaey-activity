using System.Net;
using System.Text.Json;
using Bdaey.Api.Billing;
using Bdaey.Api.Tests.Identity;
using Bdaey.Api.Tests.Platform;
using Bdaey.Api.Tests.Tenancy;
using Npgsql;
using Xunit;

namespace Bdaey.Api.Tests.Billing;

/// <summary>
/// The grants panel: what a shop has of each service, and the one writer that changes it.
///
/// The panel and the gate must never disagree, so a grant writes both rows — the platform's
/// record in tenant_services and the row the modules are checked against in entitlements — in
/// one transaction, and the read shows both. A quantity is how many of the thing the shop may
/// have; leaving it out keeps the number already granted, so re-granting never takes branches
/// away from a shop that paid for them.
///
/// Every test makes its own tenant, so nothing here moves a shop another test bills.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class BillingGrantsTests : IClassFixture<TenancyApiFactory>
{
    private const string GrantsPath = "/api/platform/tenants";

    private readonly TenancyApiFactory _factory;
    private readonly TenancyFixture _fixture;

    public BillingGrantsTests(TenancyApiFactory factory, TenancyFixture fixture)
    {
        _factory = factory;
        _fixture = fixture;
    }

    [Fact]
    public async Task A_Grant_Writes_Both_Rows_And_The_Quantity_Sticks()
    {
        var admin = await PlatformAdminSeeder.SignedInAsync(_fixture, _factory, "grants");
        var tenant = await NewTenantAsync("grant-a");

        var granted = await admin.PutJsonAsync(
            $"{GrantsPath}/{tenant}/services/{ServiceCodes.Branches}",
            new { enabled = true, quota = "{\"branches\":4}", quantity = 4 });
        Assert.Equal(HttpStatusCode.OK, granted.StatusCode);

        // The read shows the platform's record and the gate's row together.
        var branches = await GrantAsync(admin, tenant, ServiceCodes.Branches);
        Assert.True(branches.GetProperty("enabled").GetBoolean());
        Assert.Equal(EntitlementStates.Granted, branches.GetProperty("state").GetString());
        Assert.Equal(4, branches.GetProperty("quantity").GetInt32());

        // And the row the gate reads says the same, which is the whole point.
        Assert.Equal(4, await EntitlementIntAsync(tenant, ServiceCodes.Branches, "quantity"));
    }

    [Fact]
    public async Task Re_Granting_Without_A_Quantity_Keeps_The_Branches()
    {
        var admin = await PlatformAdminSeeder.SignedInAsync(_fixture, _factory, "grants-again");
        var tenant = await NewTenantAsync("grant-b");

        await admin.PutJsonAsync(
            $"{GrantsPath}/{tenant}/services/{ServiceCodes.Branches}",
            new { enabled = true, quota = "{\"branches\":6}", quantity = 6 });

        // A second grant that says nothing about quantity is a re-grant, not a cut.
        var again = await admin.PutJsonAsync(
            $"{GrantsPath}/{tenant}/services/{ServiceCodes.Branches}",
            new { enabled = true, quota = "{\"branches\":6}" });
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);

        Assert.Equal(6, (await GrantAsync(admin, tenant, ServiceCodes.Branches)).GetProperty("quantity").GetInt32());
        Assert.Equal(6, await EntitlementIntAsync(tenant, ServiceCodes.Branches, "quantity"));
    }

    [Fact]
    public async Task Revoking_Takes_The_Service_Away_In_Both_Rows()
    {
        var admin = await PlatformAdminSeeder.SignedInAsync(_fixture, _factory, "grants-revoke");
        var tenant = await NewTenantAsync("grant-c");

        await admin.PutJsonAsync(
            $"{GrantsPath}/{tenant}/services/{ServiceCodes.Facebook}",
            new { enabled = true, quota = "{}", quantity = 1 });

        var revoked = await admin.PutJsonAsync(
            $"{GrantsPath}/{tenant}/services/{ServiceCodes.Facebook}",
            new { enabled = false, quota = "{}" });
        Assert.Equal(HttpStatusCode.OK, revoked.StatusCode);

        var facebook = await GrantAsync(admin, tenant, ServiceCodes.Facebook);
        Assert.False(facebook.GetProperty("enabled").GetBoolean());
        Assert.Equal(EntitlementStates.Revoked, facebook.GetProperty("state").GetString());
        Assert.Equal(EntitlementStates.Revoked, await EntitlementTextAsync(tenant, ServiceCodes.Facebook, "state"));
    }

    [Fact]
    public async Task A_Shop_Owner_Cannot_Reach_The_Platform_Routes()
    {
        // A shop's own session, on the shop's own host. The platform API does not exist there
        // at all: the answer is 404, not 403, so the route cannot be probed for existence.
        var owner = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        var login = await owner.LoginAsync(TenancyFixture.AcmeOwnerEmail, TenancyFixture.Password);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        Assert.Equal(
            HttpStatusCode.NotFound,
            (await owner.GetAsync("/api/platform/billing/versions")).StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await owner.GetAsync($"{GrantsPath}/{TenancyFixture.TenantA}/grants")).StatusCode);
    }

    // ---- helpers ----

    private async Task<JsonElement> GrantAsync(PlatformTestClient admin, Guid tenant, string code)
    {
        var response = await admin.GetAsync($"{GrantsPath}/{tenant}/grants");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var rows = await PlatformTestClient.BodyAsync(response);
        foreach (var row in rows.EnumerateArray())
        {
            if (row.GetProperty("code").GetString() == code)
            {
                return row;
            }
        }

        throw new Xunit.Sdk.XunitException($"no grant row for {code}");
    }

    private async Task<Guid> NewTenantAsync(string prefix)
    {
        var id = Guid.NewGuid();

        await using var connection = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "insert into tenants (id, name, status) values (@id, @name, 'active')";
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@name", $"{prefix} {id:N}");
        await command.ExecuteNonQueryAsync();
        return id;
    }

    /// <summary>
    /// One column of a shop's entitlement row. entitlements is a tenant table under FORCE row
    /// level security, so the owner has to set the tenant before it can see the row at all.
    /// </summary>
    private async Task<int> EntitlementIntAsync(Guid tenant, string code, string column) =>
        (int)(await EntitlementValueAsync(tenant, code, column))!;

    private async Task<string> EntitlementTextAsync(Guid tenant, string code, string column) =>
        (string)(await EntitlementValueAsync(tenant, code, column))!;

    private async Task<object?> EntitlementValueAsync(Guid tenant, string code, string column)
    {
        await using var connection = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await connection.OpenAsync();

        await using (var scope = connection.CreateCommand())
        {
            scope.CommandText = "select set_config('app.tenant_id', @tenant, false)";
            scope.Parameters.AddWithValue("@tenant", tenant.ToString());
            await scope.ExecuteNonQueryAsync();
        }

        await using var command = connection.CreateCommand();
        command.CommandText = $"select {column} from entitlements where tenant_id = @tenant and service_code = @code";
        command.Parameters.AddWithValue("@tenant", tenant);
        command.Parameters.AddWithValue("@code", code);
        var value = await command.ExecuteScalarAsync();
        return value is DBNull ? null : value;
    }
}
