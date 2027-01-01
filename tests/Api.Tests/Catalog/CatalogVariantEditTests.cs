using System.Net;
using System.Text.Json;
using Bdaey.Api.Identity;
using Bdaey.Api.Tests.Identity;
using Bdaey.Api.Tests.Tenancy;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Bdaey.Api.Tests.Catalog;

/// <summary>
/// Editing a product's options and variants. The variants are the part that cannot be thrown
/// away and re-created: their ids are what stock rows, receipts and order lines point at, and
/// the application role has no DELETE on the table at all. A variant the caller keeps must keep
/// its id; a variant the caller drops must be retired, not removed; and the rules that apply on
/// create apply again on the way back in.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class CatalogVariantEditTests : IClassFixture<TenancyApiFactory>
{
    private const string ProductsPath = "/api/products";

    private readonly TenancyApiFactory _factory;

    public CatalogVariantEditTests(TenancyApiFactory factory) => _factory = factory;

    [Fact]
    public async Task A_Kept_Variant_Keeps_Its_Id_And_A_Dropped_One_Is_Retired()
    {
        var owner = await LoginAsync();
        var slug = Unique("edit");

        var created = await owner.PostJsonAsync(ProductsPath, new
        {
            nameAr = "منتج",
            slug,
            options = new[] { new { name = "المقاس", values = new[] { "M", "L" } } },
            variants = new[]
            {
                Variant($"SKU-{slug}-M", 10m, new[] { Pick(0, 0) }),
                Variant($"SKU-{slug}-L", 11m, new[] { Pick(0, 1) }),
            },
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var productId = (await ReadJsonAsync(created)).GetProperty("id").GetGuid();

        var before = await VariantsAsync(owner, productId);
        var keptId = before[$"SKU-{slug}-M"].Id;
        var droppedId = before[$"SKU-{slug}-L"].Id;

        // The caller keeps M at a new price and leaves L out entirely.
        var patched = await owner.PatchJsonAsync($"{ProductsPath}/{productId}", new
        {
            nameAr = "منتج",
            slug,
            version = 1,
            options = new[] { new { name = "المقاس", values = new[] { "M", "L" } } },
            variants = new[] { Variant($"SKU-{slug}-M", 12m, new[] { Pick(0, 0) }) },
        });
        Assert.Equal(HttpStatusCode.OK, patched.StatusCode);

        var after = await VariantsAsync(owner, productId);

        // The kept variant is the same row: same id, new price.
        Assert.True(after.TryGetValue($"SKU-{slug}-M", out var kept), "the kept variant disappeared");
        Assert.Equal(keptId, kept.Id);
        Assert.Equal(12m, kept.Price);
        Assert.True(kept.IsActive);

        // The dropped one is still there, still the same row, and no longer offered.
        Assert.True(after.TryGetValue($"SKU-{slug}-L", out var retired), "the dropped variant was removed");
        Assert.Equal(droppedId, retired.Id);
        Assert.False(retired.IsActive);

        // Bringing it back is the same row again, and its combination is free because a retired
        // variant does not hold one.
        var restored = await owner.PatchJsonAsync($"{ProductsPath}/{productId}", new
        {
            nameAr = "منتج",
            slug,
            version = 2,
            options = new[] { new { name = "المقاس", values = new[] { "M", "L" } } },
            variants = new[]
            {
                Variant($"SKU-{slug}-M", 12m, new[] { Pick(0, 0) }),
                Variant($"SKU-{slug}-L", 11m, new[] { Pick(0, 1) }),
            },
        });
        Assert.Equal(HttpStatusCode.OK, restored.StatusCode);

        var again = await VariantsAsync(owner, productId);
        Assert.Equal(droppedId, again[$"SKU-{slug}-L"].Id);
        Assert.True(again[$"SKU-{slug}-L"].IsActive);
    }

    [Fact]
    public async Task A_Patch_That_Repeats_A_Combination_By_Value_Id_Is_Refused()
    {
        var owner = await LoginAsync();
        var slug = Unique("combo");

        var created = await owner.PostJsonAsync(ProductsPath, new
        {
            nameAr = "منتج",
            slug,
            options = new[] { new { name = "المقاس", values = new[] { "M" } } },
            variants = new[] { Variant($"SKU-{slug}-1", 10m, new[] { Pick(0, 0) }) },
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var product = await ReadJsonAsync(created);
        var productId = product.GetProperty("id").GetGuid();
        var valueId = product.GetProperty("options")[0].GetProperty("values")[0].GetProperty("id").GetGuid();

        // Options untouched, two variants naming the same value id: the same sellable thing
        // twice. The create path checked this; a patch has to check it too.
        var refused = await owner.PatchJsonAsync($"{ProductsPath}/{productId}", new
        {
            nameAr = "منتج",
            slug,
            version = 1,
            variants = new[]
            {
                new { sku = $"SKU-{slug}-1", price = 10m, isActive = true, optionValueIds = new[] { valueId } },
                new { sku = $"SKU-{slug}-2", price = 20m, isActive = true, optionValueIds = new[] { valueId } },
            },
        });

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
    }

    /// <summary>
    /// Adding a size to a product that already exists. The product PATCH replaces the variant
    /// set, so a variant whose sku matches nothing is a new row: the one that was already there
    /// keeps its id, and the new one arrives active and priced.
    /// </summary>
    [Fact]
    public async Task A_Variant_Can_Be_Added_To_An_Existing_Product()
    {
        var owner = await LoginAsync();
        var slug = Unique("add");

        var created = await owner.PostJsonAsync(ProductsPath, new
        {
            nameAr = "منتج",
            slug,
            options = new[] { new { name = "المقاس", values = new[] { "M", "L" } } },
            variants = new[] { Variant($"SKU-{slug}-M", 10m, new[] { Pick(0, 0) }) },
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var productId = (await ReadJsonAsync(created)).GetProperty("id").GetGuid();

        var before = await VariantsAsync(owner, productId);
        Assert.Single(before);

        // The whole set goes back: the size that was there, and the one that is being added.
        var patched = await owner.PatchJsonAsync($"{ProductsPath}/{productId}", new
        {
            nameAr = "منتج",
            slug,
            version = 1,
            options = new[] { new { name = "المقاس", values = new[] { "M", "L" } } },
            variants = new[]
            {
                Variant($"SKU-{slug}-M", 10m, new[] { Pick(0, 0) }),
                Variant($"SKU-{slug}-L", 12m, new[] { Pick(0, 1) }),
            },
        });
        Assert.Equal(HttpStatusCode.OK, patched.StatusCode);

        var after = await VariantsAsync(owner, productId);
        Assert.Equal(2, after.Count);
        Assert.Equal(before[$"SKU-{slug}-M"].Id, after[$"SKU-{slug}-M"].Id);
        Assert.True(after[$"SKU-{slug}-L"].IsActive);
        Assert.Equal(12m, after[$"SKU-{slug}-L"].Price);
    }

    /// <summary>
    /// The same refusal on the other way of naming a combination: positions into the product's
    /// own options rather than value ids. A second variant that picks the same values is the same
    /// sellable thing twice, and it is refused before anything is written.
    /// </summary>
    [Fact]
    public async Task A_New_Variant_That_Repeats_A_Combination_By_Selection_Is_Refused()
    {
        var owner = await LoginAsync();
        var slug = Unique("sel");

        var created = await owner.PostJsonAsync(ProductsPath, new
        {
            nameAr = "منتج",
            slug,
            options = new[] { new { name = "المقاس", values = new[] { "M" } } },
            variants = new[] { Variant($"SKU-{slug}-1", 10m, new[] { Pick(0, 0) }) },
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var productId = (await ReadJsonAsync(created)).GetProperty("id").GetGuid();

        var refused = await owner.PatchJsonAsync($"{ProductsPath}/{productId}", new
        {
            nameAr = "منتج",
            slug,
            version = 1,
            options = new[] { new { name = "المقاس", values = new[] { "M" } } },
            variants = new[]
            {
                Variant($"SKU-{slug}-1", 10m, new[] { Pick(0, 0) }),
                Variant($"SKU-{slug}-2", 20m, new[] { Pick(0, 0) }),
            },
        });

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);

        // Nothing was written: the product still has the one variant it started with.
        var after = await VariantsAsync(owner, productId);
        Assert.Single(after);
    }

    /// <summary>
    /// A patch that sends options replaces their values, so a variant named by a value id from
    /// before that write names something that no longer exists. That is a client mistake and it
    /// has to be answered as one - a 400 with the way out in it - rather than as the foreign key
    /// violation it used to become.
    /// </summary>
    [Fact]
    public async Task A_Variant_Naming_A_Value_Id_That_The_Same_Patch_Replaced_Is_Refused()
    {
        var owner = await LoginAsync();
        var slug = Unique("stale");

        var created = await owner.PostJsonAsync(ProductsPath, new
        {
            nameAr = "منتج",
            slug,
            options = new[] { new { name = "المقاس", values = new[] { "M", "L" } } },
            variants = new[] { Variant($"SKU-{slug}-M", 10m, new[] { Pick(0, 0) }) },
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var product = await ReadJsonAsync(created);
        var productId = product.GetProperty("id").GetGuid();

        // The id the caller is holding now. The patch below replaces the option values, so this
        // id is dead by the time the variants are written.
        var staleValueId = product.GetProperty("options")[0].GetProperty("values")[0].GetProperty("id").GetGuid();

        var refused = await owner.PatchJsonAsync($"{ProductsPath}/{productId}", new
        {
            nameAr = "منتج",
            slug,
            version = 1,
            options = new[] { new { name = "المقاس", values = new[] { "M", "L" } } },
            variants = new[]
            {
                new { sku = $"SKU-{slug}-M", price = 10m, isActive = true, optionValueIds = new[] { staleValueId } },
            },
        });

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        var body = await refused.Content.ReadAsStringAsync();
        Assert.Contains("selection", body);
    }

    private sealed record VariantState(Guid Id, decimal Price, bool IsActive);

    private static async Task<Dictionary<string, VariantState>> VariantsAsync(
        AuthTestClient owner, Guid productId)
    {
        var product = await ReadJsonAsync(await owner.GetAsync($"{ProductsPath}/{productId}"));
        return product.GetProperty("variants").EnumerateArray().ToDictionary(
            variant => variant.GetProperty("sku").GetString()!,
            variant => new VariantState(
                variant.GetProperty("id").GetGuid(),
                variant.GetProperty("price").GetDecimal(),
                variant.GetProperty("isActive").GetBoolean()));
    }

    private async Task<AuthTestClient> LoginAsync()
    {
        var client = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        var response = await client.LoginAsync(TenancyFixture.AcmeOwnerEmail, TenancyFixture.Password);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return client;
    }

    private static object Variant(string sku, decimal price, object[] selection) =>
        new { sku, price, isActive = true, selection };

    private static object Pick(int option, int value) => new { option, value };

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    private static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..24];
}
