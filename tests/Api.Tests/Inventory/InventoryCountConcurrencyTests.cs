using System.Net;
using System.Text.Json;
using Bdaey.Api.Identity;
using Bdaey.Api.Tests.Identity;
using Bdaey.Api.Tests.Tenancy;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Bdaey.Api.Tests.Inventory;

/// <summary>
/// The two ways a count can go wrong when two requests touch it at once: a branch counting
/// two things at the same time, and a scan that arrives while the count is being applied. The
/// first would apply the same correction twice; the second would be recorded and then thrown
/// away without a word.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class InventoryCountConcurrencyTests : IClassFixture<TenancyApiFactory>
{
    private const string BranchesPath = "/api/branches";
    private const string ReceiptsPath = "/api/receipts";
    private const string CountsPath = "/api/counts";
    private const string ProductsPath = "/api/products";
    private const string StockPath = "/api/stock";

    private readonly TenancyApiFactory _factory;

    public InventoryCountConcurrencyTests(TenancyApiFactory factory) => _factory = factory;

    [Fact]
    public async Task A_Branch_Can_Only_Have_One_Open_Count_At_A_Time()
    {
        var owner = await LoginAsync();
        var branch = await CreateBranchAsync(owner);

        var first = await owner.PostJsonAsync(CountsPath, new { branchId = branch });
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var countId = (await ReadJsonAsync(first)).GetProperty("id").GetGuid();

        // A second count would apply the same correction again: it is refused, not recorded.
        var second = await owner.PostJsonAsync(CountsPath, new { branchId = branch });
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);

        // Once the first one is applied the branch is free again.
        Assert.Equal(HttpStatusCode.OK, (await owner.PostJsonAsync($"{CountsPath}/{countId}/apply")).StatusCode);
        var third = await owner.PostJsonAsync(CountsPath, new { branchId = branch });
        Assert.Equal(HttpStatusCode.Created, third.StatusCode);
    }

    [Fact]
    public async Task A_Scan_That_Races_An_Apply_Is_Either_Applied_Or_Refused()
    {
        var owner = await LoginAsync();
        var branch = await CreateBranchAsync(owner);
        var first = await CreateVariantAsync(owner);
        var second = await CreateVariantAsync(owner);

        Assert.Equal(
            HttpStatusCode.Created,
            (await owner.PostJsonAsync(ReceiptsPath, new
            {
                branchId = branch,
                lines = new[]
                {
                    new { variantId = first, quantity = 10 },
                    new { variantId = second, quantity = 10 },
                },
            })).StatusCode);

        var created = await owner.PostJsonAsync(CountsPath, new { branchId = branch });
        var countId = (await ReadJsonAsync(created)).GetProperty("id").GetGuid();
        Assert.Equal(
            HttpStatusCode.OK,
            (await owner.PostJsonAsync($"{CountsPath}/{countId}/scan", new { variantId = first, counted = 8 })).StatusCode);

        // The two requests race: whichever takes the count's row lock first wins, and the
        // other sees the state it left.
        var apply = owner.PostJsonAsync($"{CountsPath}/{countId}/apply");
        var scan = owner.PostJsonAsync($"{CountsPath}/{countId}/scan", new { variantId = second, counted = 9 });
        var results = await Task.WhenAll(apply, scan);

        Assert.Equal(HttpStatusCode.OK, results[0].StatusCode);

        var firstRow = await OnHandAsync(owner, branch, first);
        Assert.Equal(8, firstRow);

        // The scan either landed before the apply - and then the apply must have used it - or
        // it arrived after, and was refused. What it must never be is a 200 whose line was
        // never applied.
        if (results[1].StatusCode == HttpStatusCode.OK)
        {
            Assert.Equal(9, await OnHandAsync(owner, branch, second));
        }
        else
        {
            Assert.Equal(HttpStatusCode.Conflict, results[1].StatusCode);
            Assert.Equal(10, await OnHandAsync(owner, branch, second));
        }
    }

    private async Task<int> OnHandAsync(AuthTestClient owner, Guid branch, Guid variant)
    {
        var page = await ReadJsonAsync(await owner.GetAsync($"{StockPath}?branchId={branch}&variantId={variant}"));
        var items = page.GetProperty("items");
        return items.GetArrayLength() == 0 ? 0 : items[0].GetProperty("onHand").GetInt32();
    }

    private async Task<Guid> CreateBranchAsync(AuthTestClient owner)
    {
        var response = await owner.PostJsonAsync(
            BranchesPath, new { name = Unique("store"), isOnline = false, safetyReserve = 1 });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ReadJsonAsync(response)).GetProperty("id").GetGuid();
    }

    private async Task<Guid> CreateVariantAsync(AuthTestClient owner)
    {
        var slug = Unique("item");
        var created = await owner.PostJsonAsync(ProductsPath, new
        {
            nameAr = "منتج",
            slug,
            options = Array.Empty<object>(),
            variants = new[] { new { sku = "SKU-" + slug, price = 25m, isActive = true } },
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var product = (await ReadJsonAsync(created)).GetProperty("id").GetGuid();
        var body = await ReadJsonAsync(await owner.GetAsync($"{ProductsPath}/{product}"));
        return body.GetProperty("variants")[0].GetProperty("id").GetGuid();
    }

    private async Task<AuthTestClient> LoginAsync()
    {
        var client = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        Assert.Equal(HttpStatusCode.OK, (await client.LoginAsync(TenancyFixture.AcmeOwnerEmail, TenancyFixture.Password)).StatusCode);
        return client;
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    private static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..20];
}
