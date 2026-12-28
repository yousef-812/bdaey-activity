using System.Net;
using System.Text.Json;
using Bdaey.Api.Tests.Identity;
using Bdaey.Api.Tests.Tenancy;
using Npgsql;
using Xunit;

namespace Bdaey.Api.Tests.Inventory;

/// <summary>
/// The branch allowance belongs to the plan, not to the shop. A shop opens branches up to the
/// number the platform granted and is refused the next one with a conflict that names that
/// number, so the shop learns what to ask for instead of reading a generic refusal.
///
/// It runs on the solo tenant, which no other inventory test writes to, and it reads the
/// branches that already exist rather than assuming a count: the allowance is set relative to
/// them, so the test says the same thing whatever else has run.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class BranchLimitTests : IClassFixture<TenancyApiFactory>
{
    private const string BranchesPath = "/api/branches";

    private readonly TenancyApiFactory _factory;
    private readonly TenancyFixture _fixture;

    public BranchLimitTests(TenancyApiFactory factory, TenancyFixture fixture)
    {
        _factory = factory;
        _fixture = fixture;
    }

    [Fact]
    public async Task A_Branch_Past_The_Granted_Number_Is_Refused()
    {
        var owner = await LoginAsync(TenancyFixture.HostSolo, TenancyFixture.SoloOwnerEmail);

        var inUse = await OfflineBranchCountAsync(owner);
        var granted = inUse + 1;
        await SetBranchAllowanceAsync(TenancyFixture.TenantSolo, granted);

        try
        {
            var allowed = await owner.PostJsonAsync(
                BranchesPath, new { name = Unique("shop"), isOnline = false, safetyReserve = 1 });
            Assert.Equal(HttpStatusCode.Created, allowed.StatusCode);

            var refused = await owner.PostJsonAsync(
                BranchesPath, new { name = Unique("shop"), isOnline = false, safetyReserve = 1 });
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);

            var body = await ReadJsonAsync(refused);
            Assert.Equal("branch_limit_not_allowed", body.GetProperty("error").GetString());
            Assert.Equal(granted, body.GetProperty("granted").GetInt32());
        }
        finally
        {
            await SetBranchAllowanceAsync(
                TenancyFixture.TenantSolo, Bdaey.Api.Billing.BillingRules.IncludedOfflineBranches);
        }
    }

    [Fact]
    public async Task The_Online_Branch_Is_Not_Counted_Against_The_Allowance()
    {
        var owner = await LoginAsync(TenancyFixture.HostSolo, TenancyFixture.SoloOwnerEmail);

        var inUse = await OfflineBranchCountAsync(owner);
        await SetBranchAllowanceAsync(TenancyFixture.TenantSolo, inUse);

        try
        {
            // The allowance is used up by the offline branches, and the online pool is still
            // something the shop may have: it is not one of the branches the plan counts.
            var online = await owner.PostJsonAsync(
                BranchesPath, new { name = Unique("online"), isOnline = true, safetyReserve = 0 });
            Assert.Equal(HttpStatusCode.Created, online.StatusCode);
        }
        finally
        {
            await SetBranchAllowanceAsync(
                TenancyFixture.TenantSolo, Bdaey.Api.Billing.BillingRules.IncludedOfflineBranches);
        }
    }

    private async Task<AuthTestClient> LoginAsync(string host, string email)
    {
        var client = AuthTestClient.Create(_factory, host);
        Assert.Equal(HttpStatusCode.OK, (await client.LoginAsync(email, TenancyFixture.Password)).StatusCode);
        return client;
    }

    private static async Task<int> OfflineBranchCountAsync(AuthTestClient owner)
    {
        var branches = await ReadJsonAsync(await owner.GetAsync(BranchesPath));
        return branches.EnumerateArray().Count(b => !b.GetProperty("isOnline").GetBoolean());
    }

    private async Task SetBranchAllowanceAsync(Guid tenantId, int quantity)
    {
        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();

        await using (var setContext = conn.CreateCommand())
        {
            setContext.Transaction = tx;
            setContext.CommandText = "select set_config('app.tenant_id', @tid, true)";
            setContext.Parameters.AddWithValue("@tid", tenantId.ToString());
            await setContext.ExecuteNonQueryAsync();
        }

        await using (var upsert = conn.CreateCommand())
        {
            upsert.Transaction = tx;
            upsert.CommandText = """
                insert into entitlements (tenant_id, service_code, quantity, state)
                values (@tid, 'branches', @quantity, 'granted')
                on conflict (tenant_id, service_code)
                do update set quantity = @quantity, state = 'granted', updated_at = now()
                """;
            upsert.Parameters.AddWithValue("@tid", tenantId);
            upsert.Parameters.AddWithValue("@quantity", quantity);
            await upsert.ExecuteNonQueryAsync();
        }

        await tx.CommitAsync();
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..20];
}
