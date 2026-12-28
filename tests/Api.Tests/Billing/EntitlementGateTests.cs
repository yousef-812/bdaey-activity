using System.Net;
using System.Text.Json;
using Bdaey.Api.Tests.Identity;
using Bdaey.Api.Tests.Tenancy;
using Npgsql;
using Xunit;

namespace Bdaey.Api.Tests.Billing;

/// <summary>
/// The gate, against a real database and a real request: a service inside its period answers,
/// one whose grace has run out answers 403 service_expired with the date, and one the platform
/// revoked answers 403 service_disabled. The three answers come from one query in the middleware,
/// which is why this is a request-level test and not a unit test of a helper.
///
/// It runs on the solo tenant and puts the entitlement back the way it found it, because the
/// fixture is shared with every other test in the collection.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class EntitlementGateTests : IClassFixture<TenancyApiFactory>
{
    private const string BranchesPath = "/api/branches";

    private readonly TenancyApiFactory _factory;
    private readonly TenancyFixture _fixture;

    public EntitlementGateTests(TenancyApiFactory factory, TenancyFixture fixture)
    {
        _factory = factory;
        _fixture = fixture;
    }

    [Fact]
    public async Task A_Service_Past_Its_Grace_Answers_Service_Expired_And_A_Revoked_One_Service_Disabled()
    {
        var owner = await LoginAsync(TenancyFixture.HostSolo, TenancyFixture.SoloOwnerEmail);

        await SetEntitlementAsync(TenancyFixture.TenantSolo, "granted", null);
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync(BranchesPath)).StatusCode);

        try
        {
            await SetEntitlementAsync(TenancyFixture.TenantSolo, "granted", DateTime.UtcNow.AddMinutes(-1));

            var expired = await owner.GetAsync(BranchesPath);
            Assert.Equal(HttpStatusCode.Forbidden, expired.StatusCode);
            var expiredBody = await ReadJsonAsync(expired);
            Assert.Equal("service_expired", expiredBody.GetProperty("error").GetString());
            Assert.Equal("inventory", expiredBody.GetProperty("service").GetString());

            // Revoked with a period still ahead of it: not granted at all, whatever the date says.
            await SetEntitlementAsync(TenancyFixture.TenantSolo, "revoked", DateTime.UtcNow.AddYears(1));

            var revoked = await owner.GetAsync(BranchesPath);
            Assert.Equal(HttpStatusCode.Forbidden, revoked.StatusCode);
            Assert.Equal("service_disabled", (await ReadJsonAsync(revoked)).GetProperty("error").GetString());
        }
        finally
        {
            await SetEntitlementAsync(TenancyFixture.TenantSolo, "granted", null);
        }

        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync(BranchesPath)).StatusCode);
    }

    private async Task<AuthTestClient> LoginAsync(string host, string email)
    {
        var client = AuthTestClient.Create(_factory, host);
        Assert.Equal(HttpStatusCode.OK, (await client.LoginAsync(email, TenancyFixture.Password)).StatusCode);
        return client;
    }

    private async Task SetEntitlementAsync(Guid tenantId, string state, DateTime? expiresAt)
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
                values (@tid, 'inventory', 1, @state, @expiresAt)
                on conflict (tenant_id, service_code)
                do update set state = @state, expires_at = @expiresAt, updated_at = now()
                """;
            upsert.Parameters.AddWithValue("@tid", tenantId);
            upsert.Parameters.AddWithValue("@state", state);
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
}
