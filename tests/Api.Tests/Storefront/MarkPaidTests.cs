using System.Net;
using Bdaey.Api.Tests.Identity;
using Bdaey.Api.Tests.Tenancy;
using Xunit;

namespace Bdaey.Api.Tests.Storefront;

/// <summary>
/// A transfer order is money the shop has to see arrive: the guest pays by InstaPay or wallet,
/// and someone at the shop confirms it by hand. Marking it paid moves the order exactly once -
/// a second press is a 409 rather than a second payment - and the staff view then reads paid.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class MarkPaidTests : StorefrontTestBase
{
    public MarkPaidTests(TenancyApiFactory factory, TenancyFixture fixture)
        : base(factory, fixture)
    {
    }

    [Fact]
    public async Task A_Transfer_Order_Is_Marked_Paid_Once_And_Only_Once()
    {
        var owner = await OwnerAsync();
        await ZoneAsync(owner);
        var (_, variantId, _) = await SellableAsync(owner, price: 100m, stock: 2);

        var placed = await Guest().SendAsync(GuestRequest(HttpMethod.Post, TenancyFixture.HostA, "/api/store/orders", new
        {
            items = new[] { new { variantId, quantity = 1 } },
            fulfilment = "delivery",
            governorate = "المنوفية",
            address = new { street = "a" },
            phone = UniquePhone(),
            paymentMethod = "transfer",
        }));
        Assert.Equal(HttpStatusCode.Created, placed.StatusCode);

        var order = await ReadAsync(placed);
        Assert.Equal("unpaid", order.GetProperty("paymentStatus").GetString());
        var id = await OrderIdAsync(owner, order.GetProperty("number").GetString()!);

        var paid = await owner.PostJsonAsync($"/api/orders/{id}/mark-paid", new { });
        Assert.Equal(HttpStatusCode.OK, paid.StatusCode);
        Assert.Equal("paid", (await ReadAsync(paid)).GetProperty("paymentStatus").GetString());

        // The staff detail agrees, so the shop's list cannot show a different story.
        var detail = await ReadAsync(await owner.GetAsync($"/api/orders/{id}"));
        Assert.Equal("paid", detail.GetProperty("paymentStatus").GetString());

        // A second press is a conflict, not a second payment.
        var again = await owner.PostJsonAsync($"/api/orders/{id}/mark-paid", new { });
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
    }

    private static async Task<Guid> OrderIdAsync(AuthTestClient owner, string number)
    {
        var page = await ReadAsync(await owner.GetAsync("/api/orders"));
        foreach (var item in page.GetProperty("items").EnumerateArray())
        {
            if (item.GetProperty("number").GetString() == number)
            {
                return item.GetProperty("id").GetGuid();
            }
        }

        throw new InvalidOperationException($"order {number} is not on the staff list");
    }
}
