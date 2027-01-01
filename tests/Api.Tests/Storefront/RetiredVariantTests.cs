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
///
/// The product keeps at least one variant - the API refuses a product with none - so this buys
/// the size that is about to be retired and leaves the other one on sale.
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

        var slug = $"rt-{Guid.NewGuid():N}"[..20];
        var retiredSku = $"SKU-{slug}-M";
        var keptSku = $"SKU-{slug}-L";

        var created = await owner.PostJsonAsync("/api/products", new
        {
            nameAr = "منتج",
            slug,
            status = "active",
            options = new[] { new { name = "المقاس", values = new[] { "M", "L" } } },
            variants = new[]
            {
                new { sku = retiredSku, price = 100m, isActive = true, selection = new[] { new { option = 0, value = 0 } } },
                new { sku = keptSku, price = 120m, isActive = true, selection = new[] { new { option = 0, value = 1 } } },
            },
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var document = await ReadAsync(created);
        var productId = document.GetProperty("id").GetGuid();
        var version = document.GetProperty("version").GetInt32();
        var variants = document.GetProperty("variants").EnumerateArray().ToList();
        var retiredId = variants.Single(v => v.GetProperty("sku").GetString() == retiredSku).GetProperty("id").GetGuid();
        var keptId = variants.Single(v => v.GetProperty("sku").GetString() == keptSku).GetProperty("id").GetGuid();
        var keptValueId = document.GetProperty("options")[0].GetProperty("values")[1].GetProperty("id").GetGuid();

        // Stock, so a guest can buy the size that is about to be retired.
        var main = await MainBranchAsync(owner);
        Assert.Equal(
            HttpStatusCode.OK,
            (await owner.PatchJsonAsync($"/api/branches/{main}", new { isOnline = true, safetyReserve = 0 })).StatusCode);
        Assert.Equal(
            HttpStatusCode.Created,
            (await owner.PostJsonAsync("/api/receipts", new
            {
                branchId = main,
                lines = new[] { new { variantId = retiredId, quantity = 2 } },
            })).StatusCode);

        var placed = await Guest().SendAsync(GuestRequest(HttpMethod.Post, TenancyFixture.HostA, "/api/store/orders", new
        {
            items = new[] { new { variantId = retiredId, quantity = 1 } },
            fulfilment = "delivery",
            governorate = "المنوفية",
            address = new { street = "a" },
            phone = UniquePhone(),
            paymentMethod = "transfer",
        }));
        Assert.Equal(HttpStatusCode.Created, placed.StatusCode);
        var number = (await ReadAsync(placed)).GetProperty("number").GetString()!;

        // The shop stops selling it the way the dashboard does: the product is patched with the
        // set it should keep, and the size left out is retired rather than removed.
        var patched = await owner.PatchJsonAsync($"/api/products/{productId}", new
        {
            nameAr = "منتج",
            slug,
            version,
            options = new[] { new { name = "المقاس", values = new[] { "M", "L" } } },
            variants = new[]
            {
                new { id = keptId, sku = keptSku, price = 120m, isActive = true, optionValueIds = new[] { keptValueId } },
            },
        });
        Assert.True(
            patched.StatusCode == HttpStatusCode.OK,
            $"retiring the variant was refused: {await patched.Content.ReadAsStringAsync()}");

        // The storefront offers the size that is still sold, and not the one that was retired.
        var page = await Guest().SendAsync(
            GuestRequest(HttpMethod.Get, TenancyFixture.HostA, $"/api/store/products/{slug}"));
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var detail = await ReadAsync(page);
        var offered = detail.GetProperty("variants").EnumerateArray().ToList();
        Assert.DoesNotContain(offered, variant => variant.GetProperty("id").GetGuid() == retiredId);
        Assert.Contains(offered, variant => variant.GetProperty("id").GetGuid() == keptId);

        // The order that bought the retired size still reads, line and price.
        var orderId = await OrderIdAsync(owner, number);
        var order = await ReadAsync(await owner.GetAsync($"/api/orders/{orderId}"));
        var line = order.GetProperty("items").EnumerateArray()
            .Single(item => item.GetProperty("variantId").GetGuid() == retiredId);
        Assert.Equal(100m, line.GetProperty("unitPrice").GetDecimal());
        Assert.Equal(1, line.GetProperty("quantity").GetInt32());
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
