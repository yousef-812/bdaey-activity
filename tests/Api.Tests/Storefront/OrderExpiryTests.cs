using System.Net;
using Bdaey.Api.Storefront;
using Bdaey.Api.Tests.Identity;
using Bdaey.Api.Tests.Tenancy;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Bdaey.Api.Tests.Storefront;

/// <summary>
/// The expiry job: an unpaid transfer order that ran out of time stops holding stock, once,
/// and a second run finds nothing left to do.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class OrderExpiryTests : StorefrontTestBase
{
    public OrderExpiryTests(TenancyApiFactory factory, TenancyFixture fixture) : base(factory, fixture)
    {
    }

    [Fact]
    public async Task An_Expired_Transfer_Order_Is_Cancelled_Once_And_Gives_Its_Stock_Back()
    {
        var owner = await OwnerAsync();
        await ZoneAsync(owner);
        var (_, variantId, _) = await SellableAsync(owner, stock: 3);

        var guest = Guest();
        var placed = await guest.SendAsync(GuestRequest(HttpMethod.Post, TenancyFixture.HostA, "/api/store/orders", new
        {
            items = new[] { new { variantId, quantity = 2 } },
            fulfilment = "delivery",
            governorate = "المنوفية",
            address = new { street = "a" },
            phone = UniquePhone(),
            paymentMethod = "transfer",
        }));
        Assert.Equal(HttpStatusCode.Created, placed.StatusCode);
        var number = (await ReadAsync(placed)).GetProperty("number").GetString();

        // The hold is on: two of the three units are promised.
        var reservedBefore = await ReservedAsync(variantId);
        Assert.Equal(2, reservedBefore);

        // Time passes: the order is now past its expiry.
        await TenantDatabase.ExecuteAsync(
            Fixture,
            TenancyFixture.TenantA,
            "update orders set expires_at = now() - interval '1 hour' where number = @number",
            parameters => parameters.AddWithValue("@number", number!));

        var job = new OrderExpiryJob(Configuration());
        var first = await job.RunAsync(CancellationToken.None);
        Assert.Contains(first, _ => true);
        Assert.Equal(0, await ReservedAsync(variantId));

        var detail = await FindByNumberAsync(owner, number!);
        Assert.Equal("cancelled", detail.GetProperty("status").GetString());

        // A second run has nothing to do: the order already moved.
        var second = await job.RunAsync(CancellationToken.None);
        Assert.DoesNotContain(second, _ => true);
    }

    private IConfiguration Configuration() =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Migrations"] = Fixture.OwnerConnectionString,
            })
            .Build();

    private Task<int> ReservedAsync(Guid variantId) =>
        TenantDatabase.ScalarAsync<int>(
            Fixture,
            TenancyFixture.TenantA,
            "select coalesce(sum(reserved), 0)::int from stock where variant_id = @variant",
            parameters => parameters.AddWithValue("@variant", variantId));

    private async Task<System.Text.Json.JsonElement> FindByNumberAsync(AuthTestClient owner, string number)
    {
        var page = await ReadAsync(await owner.GetAsync("/api/orders"));
        foreach (var item in page.GetProperty("items").EnumerateArray())
        {
            if (item.GetProperty("number").GetString() == number)
            {
                return await ReadAsync(await owner.GetAsync($"/api/orders/{item.GetProperty("id").GetGuid()}"));
            }
        }

        throw new InvalidOperationException($"order {number} not found");
    }
}
