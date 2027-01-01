using System.Net;
using System.Text.Json;
using Bdaey.Api.Billing;
using Bdaey.Api.Tests.Identity;
using Bdaey.Api.Tests.Tenancy;
using Npgsql;
using Xunit;

namespace Bdaey.Api.Tests.Inventory;

/// <summary>
/// A branch allowance the platform granted for a period stops counting when the period does. The
/// shop falls back to the branches the base subscription includes, so an expired grant cannot be
/// used to open a branch the plan no longer covers and would bill for.
///
/// The test has to put the shop at the included allowance first: with branches to spare, both the
/// old rule and the new one allow the branch, and the test would pass without proving anything.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class ExpiredBranchGrantTests : IClassFixture<TenancyApiFactory>
{
    private const string BranchesPath = "/api/branches";

    private readonly TenancyApiFactory _factory;
    private readonly TenancyFixture _fixture;

    public ExpiredBranchGrantTests(TenancyApiFactory factory, TenancyFixture fixture)
    {
        _factory = factory;
        _fixture = fixture;
    }

    [Fact]
    public async Task An_Expired_Branch_Grant_Refuses_A_New_Branch()
    {
        var owner = await LoginAsync(TenancyFixture.HostSolo, TenancyFixture.SoloOwnerEmail);

        var inUse = await OfflineBranchCountAsync(owner);
        await SetBranchAllowanceAsync(TenancyFixture.TenantSolo, BillingRules.IncludedOfflineBranches, null);

        try
        {
            while (inUse < BillingRules.IncludedOfflineBranches)
            {
                var opened = await owner.PostJsonAsync(
                    BranchesPath, new { name = Unique("shop"), isOnline = false, safetyReserve = 1 });
                Assert.Equal(HttpStatusCode.Created, opened.StatusCode);
                inUse++;
            }

            // A grant for one more branch, which ran out yesterday.
            await SetBranchAllowanceAsync(TenancyFixture.TenantSolo, inUse + 1, DateTime.UtcNow.AddDays(-1));

            var refused = await owner.PostJsonAsync(
                BranchesPath, new { name = Unique("shop"), isOnline = false, safetyReserve = 1 });

            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            var body = await ReadJsonAsync(refused);
            Assert.Equal("branch_limit_not_allowed", body.GetProperty("error").GetString());
            Assert.Equal(BillingRules.IncludedOfflineBranches, body.GetProperty("granted").GetInt32());
        }
        finally
        {
            await SetBranchAllowanceAsync(TenancyFixture.TenantSolo, BillingRules.IncludedOfflineBranches, null);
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

    private async Task SetBranchAllowanceAsync(Guid tenantId, int quantity, DateTime? expiresAt)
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
                insert into entitlements (tenant_id, service_code, quantity, state, expires_at)
                values (@tid, 'branches', @quantity, 'granted', @expiresAt)
                on conflict (tenant_id, service_code)
                do update set quantity = @quantity, state = 'granted', expires_at = @expiresAt, updated_at = now()
                """;
            upsert.Parameters.AddWithValue("@tid", tenantId);
            upsert.Parameters.AddWithValue("@quantity", quantity);
            upsert.Parameters.AddWithValue("@expiresAt", (object?)expiresAt ?? DBNull.Value);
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
