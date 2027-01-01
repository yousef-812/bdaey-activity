using System.Net;
using Bdaey.Api.Tests.Identity;
using Bdaey.Api.Tests.Tenancy;
using Xunit;

namespace Bdaey.Api.Tests.Storefront;

/// <summary>
/// The sales ledger is the money fact behind the 2% commission: a delivered order appends a sale
/// row for its goods amount in the same transaction that moves it, and a return appends the
/// opposite row for the same amount.
///
/// The test drives the real order flow end to end and reads the row back from the database,
/// because a ledger that nothing writes would leave every invoice's commission at zero and no
/// test would notice. It also checks that delivering twice is refused, so a second press cannot
/// bill the commission twice.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class SalesLedgerTests : StorefrontTestBase
{
    public SalesLedgerTests(TenancyApiFactory factory, TenancyFixture fixture)
        : base(factory, fixture)
    {
    }

    [Fact]
    public async Task A_Delivered_Order_Appends_Its_Sales_Ledger_Row()
    {
        var owner = await OwnerAsync();
        await ZoneAsync(owner);
        var (_, variantId, _) = await SellableAsync(owner, price: 100m, stock: 3);

        var placed = await Guest().SendAsync(GuestRequest(HttpMethod.Post, TenancyFixture.HostA, "/api/store/orders", new
        {
            items = new[] { new { variantId, quantity = 2 } },
            fulfilment = "delivery",
            governorate = "المنوفية",
            address = new { street = "a" },
            phone = UniquePhone(),
            paymentMethod = "cod",
        }));
        Assert.Equal(HttpStatusCode.Created, placed.StatusCode);

        var order = await ReadAsync(placed);
        // The guest's answer carries the order number, not the id; the id is the staff side's.
        var id = await OrderIdAsync(owner, order.GetProperty("number").GetString()!);
        var subtotal = order.GetProperty("subtotal").GetDecimal();
        var discount = order.GetProperty("discount").GetDecimal();

        // Nothing is earned until the goods are delivered.
        Assert.Equal(0, await LedgerCountAsync(id, "sale"));

        foreach (var step in new[] { "confirm", "ship", "deliver" })
        {
            var moved = await owner.PostJsonAsync($"/api/orders/{id}/{step}", new { note = (string?)null });
            Assert.Equal(HttpStatusCode.OK, moved.StatusCode);
        }

        // One sale row, for the goods amount and not the delivery fee.
        Assert.Equal(1, await LedgerCountAsync(id, "sale"));
        Assert.Equal(subtotal - discount, await LedgerAmountAsync(id, "sale"));

        // Delivering again is refused, so the commission cannot be earned twice.
        var again = await owner.PostJsonAsync($"/api/orders/{id}/deliver", new { note = (string?)null });
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal(1, await LedgerCountAsync(id, "sale"));

        // A return takes the same amount back off.
        var returned = await owner.PostJsonAsync($"/api/orders/{id}/return", new { note = (string?)null });
        Assert.Equal(HttpStatusCode.OK, returned.StatusCode);
        Assert.Equal(1, await LedgerCountAsync(id, "return"));
        Assert.Equal(subtotal - discount, await LedgerAmountAsync(id, "return"));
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

    private Task<int> LedgerCountAsync(Guid orderId, string kind) =>
        TenantDatabase.ScalarAsync<int>(
            Fixture,
            TenancyFixture.TenantA,
            "select count(*)::int from sales_ledger where order_id = @id and kind = @kind",
            parameters =>
            {
                parameters.AddWithValue("@id", orderId);
                parameters.AddWithValue("@kind", kind);
            });

    private Task<decimal> LedgerAmountAsync(Guid orderId, string kind) =>
        TenantDatabase.ScalarAsync<decimal>(
            Fixture,
            TenancyFixture.TenantA,
            "select coalesce(sum(amount), 0)::numeric(12,2) from sales_ledger where order_id = @id and kind = @kind",
            parameters =>
            {
                parameters.AddWithValue("@id", orderId);
                parameters.AddWithValue("@kind", kind);
            });
}
