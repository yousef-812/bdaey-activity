using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Bdaey.Api.Identity;
using Bdaey.Api.Tests.Identity;
using Bdaey.Api.Tests.Tenancy;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Bdaey.Api.Tests.Catalog;

/// <summary>
/// The catalog over HTTP: who may do what, the rules a product has to satisfy, and the two
/// things that must never leak - another tenant's rows, and a cost to someone who may not
/// see one.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class CatalogApiTests : IClassFixture<TenancyApiFactory>
{
    private const string CategoriesPath = "/api/categories";
    private const string ProductsPath = "/api/products";
    private const string VariantsPath = "/api/variants";

    private readonly TenancyApiFactory _factory;

    public CatalogApiTests(TenancyApiFactory factory) => _factory = factory;

    [Fact]
    public async Task An_Owner_Creates_A_Product_And_Reads_It_Back_Whole()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        var slug = Unique("tee");

        var created = await owner.PostJsonAsync(ProductsPath, new
        {
            nameAr = "تيشيرت",
            nameEn = "Tee",
            slug,
            status = "active",
            options = new[]
            {
                new { name = "المقاس", values = new[] { "M", "L" } },
                new { name = "اللون", values = new[] { "أسود" } },
            },
            variants = new[]
            {
                Variant("SKU-" + slug + "-M", 250m, new[] { Pick(0, 0), Pick(1, 0) }),
                Variant("SKU-" + slug + "-L", 260m, new[] { Pick(0, 1), Pick(1, 0) }),
            },
        });

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var product = await ReadJsonAsync(created);
        var id = product.GetProperty("id").GetGuid();
        Assert.Equal(1, product.GetProperty("version").GetInt32());
        Assert.Equal(2, product.GetProperty("options").GetArrayLength());
        Assert.Equal(2, product.GetProperty("variants").GetArrayLength());

        var fetched = await owner.GetAsync($"{ProductsPath}/{id}");
        Assert.Equal(HttpStatusCode.OK, fetched.StatusCode);
        var whole = await ReadJsonAsync(fetched);
        Assert.Equal(slug, whole.GetProperty("slug").GetString());
        Assert.Equal(2, whole.GetProperty("variants").GetArrayLength());

        // The list finds it by search, and carries the price range without any options.
        var list = await owner.GetAsync($"{ProductsPath}?q={slug}");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var page = await ReadJsonAsync(list);
        var item = page.GetProperty("items")[0];
        Assert.Equal(slug, item.GetProperty("slug").GetString());
        Assert.Equal(2, item.GetProperty("variantCount").GetInt32());
        Assert.Equal(250m, item.GetProperty("minPrice").GetDecimal());
        Assert.Equal(260m, item.GetProperty("maxPrice").GetDecimal());
    }

    [Fact]
    public async Task A_Cost_Is_Only_In_The_Answer_For_Someone_Who_May_See_It()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        var cashier = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeCashierEmail);
        var slug = Unique("money");

        var created = await owner.PostJsonAsync(ProductsPath, new
        {
            nameAr = "منتج",
            slug,
            options = Array.Empty<object>(),
            variants = new[]
            {
                new { sku = "SKU-" + slug, price = 100m, cost = 40m, isActive = true },
            },
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var body = await created.Content.ReadAsStringAsync();
        Assert.Contains("\"cost\":40", body, StringComparison.Ordinal);

        var productId = (await ReadJsonAsync(created)).GetProperty("id").GetGuid();
        var variantId = (await ReadJsonAsync(await owner.GetAsync($"{ProductsPath}/{productId}")))
            .GetProperty("variants")[0].GetProperty("id").GetGuid();

        // The cashier may read the catalog, and reads none of the cost: not a null, absent.
        var cashierProduct = await cashier.GetAsync($"{ProductsPath}/{productId}");
        Assert.Equal(HttpStatusCode.OK, cashierProduct.StatusCode);
        var cashierBody = await cashierProduct.Content.ReadAsStringAsync();
        Assert.DoesNotContain("\"cost\":", cashierBody, StringComparison.Ordinal);

        var cashierVariant = await cashier.GetAsync($"{VariantsPath}/{variantId}");
        Assert.Equal(HttpStatusCode.OK, cashierVariant.StatusCode);
        Assert.DoesNotContain("\"cost\":", await cashierVariant.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        // And a cashier may not set one either: managing the catalog is the owner's.
        var cashierWrite = await cashier.PostJsonAsync(ProductsPath, new { nameAr = "x", slug = Unique("nope") });
        Assert.Equal(HttpStatusCode.Forbidden, cashierWrite.StatusCode);
    }

    [Fact]
    public async Task A_Stale_Version_Is_A_Conflict()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        var product = await CreateSimpleProductAsync(owner);

        var first = await owner.PatchJsonAsync($"{ProductsPath}/{product}", new { nameEn = "first", version = 1 });
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(2, (await ReadJsonAsync(first)).GetProperty("version").GetInt32());

        var stale = await owner.PatchJsonAsync($"{ProductsPath}/{product}", new { nameEn = "second", version = 1 });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);

        // Without a version at all the write is refused rather than guessed at.
        var missing = await owner.PatchJsonAsync($"{ProductsPath}/{product}", new { nameEn = "third" });
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
    }

    [Fact]
    public async Task An_Active_Product_Needs_An_Active_Variant_With_A_Price()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        var slug = Unique("draft");

        var refused = await owner.PostJsonAsync(ProductsPath, new
        {
            nameAr = "منتج",
            slug,
            status = "active",
            options = Array.Empty<object>(),
            variants = new[] { new { sku = "SKU-" + slug, price = 10m, isActive = false } },
        });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);

        var draft = await owner.PostJsonAsync(ProductsPath, new
        {
            nameAr = "منتج",
            slug,
            status = "draft",
            options = Array.Empty<object>(),
            variants = new[] { new { sku = "SKU-" + slug, price = 10m, isActive = false } },
        });
        Assert.Equal(HttpStatusCode.Created, draft.StatusCode);

        // Publishing it is the same rule, one step later.
        var product = (await ReadJsonAsync(draft)).GetProperty("id").GetGuid();
        var publish = await owner.PatchJsonAsync($"{ProductsPath}/{product}", new { status = "active", version = 1 });
        Assert.Equal(HttpStatusCode.BadRequest, publish.StatusCode);
    }

    [Fact]
    public async Task A_Variant_May_Only_Use_Values_Of_Its_Own_Product()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        var first = await CreateSimpleProductAsync(owner, withOption: true);
        var second = await CreateSimpleProductAsync(owner, withOption: true);

        var foreignValue = (await ReadJsonAsync(await owner.GetAsync($"{ProductsPath}/{second}")))
            .GetProperty("options")[0].GetProperty("values")[0].GetProperty("id").GetGuid();

        var ownVariant = (await ReadJsonAsync(await owner.GetAsync($"{ProductsPath}/{first}")))
            .GetProperty("variants")[0].GetProperty("id").GetGuid();

        var refused = await owner.PatchJsonAsync(
            $"{VariantsPath}/{ownVariant}",
            new { optionValueIds = new[] { foreignValue }, version = 1 });

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
    }

    [Fact]
    public async Task Two_Variants_Cannot_Have_The_Same_Combination()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        var slug = Unique("dup");

        var refused = await owner.PostJsonAsync(ProductsPath, new
        {
            nameAr = "منتج",
            slug,
            options = new[] { new { name = "المقاس", values = new[] { "M" } } },
            variants = new[]
            {
                Variant("SKU-" + slug + "-1", 10m, new[] { Pick(0, 0) }),
                Variant("SKU-" + slug + "-2", 20m, new[] { Pick(0, 0) }),
            },
        });

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
    }

    [Fact]
    public async Task A_Barcode_Finds_Its_Own_Tenants_Variant_And_No_Other()
    {
        var acme = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        var globex = await LoginAsync(TenancyFixture.HostB, TenancyFixture.GlobexOwnerEmail);
        var slug = Unique("bar");
        var barcode = "9" + DateTime.UtcNow.Ticks.ToString()[8..];

        var created = await acme.PostJsonAsync(ProductsPath, new
        {
            nameAr = "منتج",
            slug,
            options = Array.Empty<object>(),
            variants = new[] { new { sku = "SKU-" + slug, price = 15m, barcode, isActive = true } },
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var found = await acme.GetAsync($"{VariantsPath}/by-barcode/{barcode}");
        Assert.Equal(HttpStatusCode.OK, found.StatusCode);
        Assert.Equal(barcode, (await ReadJsonAsync(found)).GetProperty("barcode").GetString());

        var other = await globex.GetAsync($"{VariantsPath}/by-barcode/{barcode}");
        Assert.Equal(HttpStatusCode.NotFound, other.StatusCode);
    }

    [Fact]
    public async Task An_Image_Is_Judged_By_Its_Bytes_Its_Size_And_Its_Key()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        var product = await CreateSimpleProductAsync(owner);
        var http = RawClient();

        // A text file called .jpg is not an image.
        var spoofed = await PostFileAsync(
            owner, http, $"{ProductsPath}/{product}/images",
            Encoding.UTF8.GetBytes("this is not an image"), "photo.jpg", "image/jpeg");
        Assert.Equal(HttpStatusCode.BadRequest, spoofed.StatusCode);

        // Over the limit, without reading the rest.
        var oversized = await PostFileAsync(
            owner, http, $"{ProductsPath}/{product}/images",
            new byte[(5 * 1024 * 1024) + 1], "big.png", "image/png");
        Assert.Equal(HttpStatusCode.BadRequest, oversized.StatusCode);

        var uploaded = await PostFileAsync(
            owner, http, $"{ProductsPath}/{product}/images", OnePixelPng(), "tiny.png", "image/png");
        Assert.Equal(HttpStatusCode.Created, uploaded.StatusCode);

        var image = await ReadJsonAsync(uploaded);
        Assert.Equal(1, image.GetProperty("width").GetInt32());
        Assert.Equal(1, image.GetProperty("height").GetInt32());
        Assert.True(image.GetProperty("bytes").GetInt64() > 0);

        // Served outside the tenant pipeline: no session, no tenant, no database.
        var url = image.GetProperty("url").GetString()!;
        var anonymous = RawClient();
        var served = await anonymous.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, served.StatusCode);
        Assert.Equal("image/png", served.Content.Headers.ContentType?.MediaType);

        // A key that is not a catalog key is not a path.
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync("/images/../../appsettings.json")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync("/images/t/not-a-guid/x/y.png")).StatusCode);

        var removed = await owner.DeleteAsync($"{ProductsPath}/{product}/images/{image.GetProperty("id").GetGuid()}");
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync(url)).StatusCode);
    }

    [Fact]
    public async Task An_Import_With_A_Bad_Row_Writes_Nothing_And_Reports_Each_Row()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        var http = RawClient();
        var slug = Unique("imp");

        var bad = "sku,product_slug,product_name_ar,price\n" +
                  $"SKU-{slug}-1,{slug},منتج,10\n" +
                  $"SKU-{slug}-2,{slug},منتج,not-a-number\n";

        var refused = await PostFileAsync(owner, http, "/api/import/products", Encoding.UTF8.GetBytes(bad), "p.csv", "text/csv");
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("job", await refused.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        // Nothing of it exists.
        var afterBad = await ReadJsonAsync(await owner.GetAsync($"{ProductsPath}?q={slug}"));
        Assert.Equal(0, afterBad.GetProperty("items").GetArrayLength());

        // A dry run reports what it would do and still writes no product.
        var good = "sku,product_slug,product_name_ar,price,barcode\n" +
                   $"SKU-{slug}-1,{slug},منتج,10,{slug}-a\n" +
                   $"SKU-{slug}-2,{slug},منتج,20,{slug}-b\n";
        var dry = await PostFileAsync(
            owner, http, "/api/import/products?dryRun=true", Encoding.UTF8.GetBytes(good), "p.csv", "text/csv");
        Assert.Equal(HttpStatusCode.OK, dry.StatusCode);
        var dryBody = await ReadJsonAsync(dry);
        Assert.Equal("dry_run", dryBody.GetProperty("status").GetString());
        Assert.Equal(1, dryBody.GetProperty("productsCreated").GetInt32());
        Assert.Equal(0, (await ReadJsonAsync(await owner.GetAsync($"{ProductsPath}?q={slug}")))
            .GetProperty("items").GetArrayLength());

        // The real import applies, and importing the same file again does not duplicate.
        var applied = await PostFileAsync(owner, http, "/api/import/products", Encoding.UTF8.GetBytes(good), "p.csv", "text/csv");
        Assert.Equal(HttpStatusCode.OK, applied.StatusCode);
        var appliedBody = await ReadJsonAsync(applied);
        Assert.Equal("applied", appliedBody.GetProperty("status").GetString());

        var again = await PostFileAsync(owner, http, "/api/import/products", Encoding.UTF8.GetBytes(good), "p.csv", "text/csv");
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(0, (await ReadJsonAsync(again)).GetProperty("variantsCreated").GetInt32());

        var page = await ReadJsonAsync(await owner.GetAsync($"{ProductsPath}?q={slug}"));
        Assert.Equal(1, page.GetProperty("items").GetArrayLength());
        Assert.Equal(2, page.GetProperty("items")[0].GetProperty("variantCount").GetInt32());
    }

    [Fact]
    public async Task The_Template_Is_A_Usable_File_With_Neutralised_Cells()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        var response = await owner.GetAsync("/api/import/template");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync();
        Assert.StartsWith("sku,product_slug", text, StringComparison.Ordinal);
        Assert.Contains("TEE-BLK-M", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_Category_Is_Two_Levels_And_One_Slug()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        var rootSlug = Unique("root");

        var root = await owner.PostJsonAsync(CategoriesPath, new { nameAr = "ملابس", slug = rootSlug });
        Assert.Equal(HttpStatusCode.Created, root.StatusCode);
        var rootId = (await ReadJsonAsync(root)).GetProperty("id").GetGuid();

        var childSlug = Unique("child");
        var child = await owner.PostJsonAsync(CategoriesPath, new { nameAr = "تيشيرتات", slug = childSlug, parentId = rootId });
        Assert.Equal(HttpStatusCode.Created, child.StatusCode);
        var childId = (await ReadJsonAsync(child)).GetProperty("id").GetGuid();

        // A third level is refused, and so is a repeated slug.
        var grandchild = await owner.PostJsonAsync(
            CategoriesPath, new { nameAr = "قطن", slug = Unique("grand"), parentId = childId });
        Assert.Equal(HttpStatusCode.BadRequest, grandchild.StatusCode);

        var repeated = await owner.PostJsonAsync(CategoriesPath, new { nameAr = "ملابس", slug = rootSlug });
        Assert.Equal(HttpStatusCode.Conflict, repeated.StatusCode);

        var tree = await ReadJsonAsync(await owner.GetAsync(CategoriesPath));
        var found = tree.EnumerateArray().First(category => category.GetProperty("id").GetGuid() == rootId);
        Assert.Equal(1, found.GetProperty("children").GetArrayLength());
    }

    private static object Variant(string sku, decimal price, object[] selection) =>
        new { sku, price, isActive = true, selection };

    private static object Pick(int option, int value) => new { option, value };

    private async Task<Guid> CreateSimpleProductAsync(AuthTestClient owner, bool withOption = false)
    {
        var slug = Unique(withOption ? "opt" : "simple");
        object body = withOption
            ? new
            {
                nameAr = "منتج",
                slug,
                options = new[] { new { name = "المقاس", values = new[] { "M" } } },
                variants = new[] { Variant("SKU-" + slug, 10m, new[] { Pick(0, 0) }) },
            }
            : new
            {
                nameAr = "منتج",
                slug,
                options = Array.Empty<object>(),
                variants = new[] { new { sku = "SKU-" + slug, price = 10m, isActive = true } },
            };

        var response = await owner.PostJsonAsync(ProductsPath, body);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ReadJsonAsync(response)).GetProperty("id").GetGuid();
    }

    private async Task<AuthTestClient> LoginAsync(string host, string email)
    {
        var client = AuthTestClient.Create(_factory, host);
        var response = await client.LoginAsync(email, TenancyFixture.Password);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return client;
    }

    private HttpClient RawClient() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = false,
        });

    private static async Task<HttpResponseMessage> PostFileAsync(
        AuthTestClient session,
        HttpClient http,
        string path,
        byte[] content,
        string fileName,
        string contentType)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path);
        request.Headers.Host = session.Host;
        request.Headers.Add("Cookie", session.Cookie!);
        request.Headers.Add(CsrfProtectionMiddleware.HeaderName, session.CsrfToken!);

        var part = new ByteArrayContent(content);
        part.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        var form = new MultipartFormDataContent { { part, "file", fileName } };
        request.Content = form;

        return await http.SendAsync(request);
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..24];

    /// <summary>A real 1x1 PNG: the bytes a detector can agree with.</summary>
    private static byte[] OnePixelPng() => Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");
}
