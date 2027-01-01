using System.Net;
using Bdaey.Api.Tests.Identity;
using Bdaey.Api.Tests.Tenancy;
using Xunit;

namespace Bdaey.Api.Tests.Storefront;

/// <summary>
/// A variant is retired, never deleted: stock rows, receipts and order lines all point at it, so
/// the row stays and only stops being offered. The dashboard relies on exactly this when it sends
/// a product's whole variant set back, so the pair of facts is worth a test of its own: the shop
/// can stop selling a size without the order that bought it becoming unreadable.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class RetiredVariantTests : StorefrontTestBase
{
    public RetiredVariantTests(TenancyApiFactory factory, TenancyFixture fixture)
        : base(factory, fixture)
    {
    }

    [Fact]
    public async Task A_Retired_Variant_Leaves_The_Storefront_But_The_Order_That_Bought_It_Still_Reads()
    {
        var owner = await OwnerAsync();
        await ZoneAsync(owner);
        var (productId, variantId, _) = await SellableAsync(owner, price: 100m, stock: 2);

        var product = await ReadAsync(await owner.GetAsync($"/api/products/{productId}"));
        var slug = product.GetProperty("slug").GetString()!;
        var version = product.GetProperty("version").GetInt32();

        // A guest buys the variant while it is still on the shelf.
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
        var number = (await ReadAsync(placed)).GetProperty("number").GetString()!;

        // The shop stops selling it. The variant is not deleted: the product is patched with the
        // set it should keep, and the one left out is switched off rather than removed. This is
        // the call the dashboard makes, so the test makes the same one.
        var retired = await owner.PatchJsonAsync($"/api/products/{productId}", new
        {
            nameAr = product.GetProperty("nameAr").GetString(),
            slug,
            version,
            options = Array.Empty<object>(),
            variants = Array.Empty<object>(),
        });
        Assert.True(
            retired.StatusCode == HttpStatusCode.OK,
            $"retiring the variant was refused: {await retired.Content.ReadAsStringAsync()}");

        // The storefront no longer offers it. A product with nothing left to sell is not a page
        // any more, so a 404 is the same answer as a page without the variant on it.
        var page = await Guest().SendAsync(
            GuestRequest(HttpMethod.Get, TenancyFixture.HostA, $"/api/store/products/{slug}"));
        if (page.StatusCode == HttpStatusCode.OK)
        {
            var detail = await ReadAsync(page);
            Assert.DoesNotContain(
                detail.GetProperty("variants").EnumerateArray(),
                variant => variant.GetProperty("id").GetGuid() == variantId);
        }
        else
        {
            Assert.Equal(HttpStatusCode.NotFound, page.StatusCode);
        }

        // The order that bought it still reads, with its line and its price.
        var orderId = await OrderIdAsync(owner, number);
        var order = await ReadAsync(await owner.GetAsync($"/api/orders/{orderId}"));
        var items = order.GetProperty("items").EnumerateArray().ToList();
        Assert.Contains(items, item => item.GetProperty("variantId").GetGuid() == variantId);
        Assert.Equal(100m, items.Single(item => item.GetProperty("variantId").GetGuid() == variantId)
            .GetProperty("unitPrice").GetDecimal());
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
