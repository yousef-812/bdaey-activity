using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Bdaey.Api.Identity;
using Bdaey.Api.Tests.Identity;
using Bdaey.Api.Tests.Tenancy;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Bdaey.Api.Tests.Storefront;

/// <summary>
/// The scaffolding every storefront test needs: an owner with a catalogue, stock in the
/// online branch, a delivery zone, and an anonymous client that carries only the host a
/// browser would send.
/// </summary>
public abstract class StorefrontTestBase : IClassFixture<TenancyApiFactory>
{
    protected StorefrontTestBase(TenancyApiFactory factory, TenancyFixture fixture)
    {
        Factory = factory;
        Fixture = fixture;
    }

    protected TenancyApiFactory Factory { get; }

    protected TenancyFixture Fixture { get; }

    protected async Task<AuthTestClient> OwnerAsync()
    {
        var client = AuthTestClient.Create(Factory, TenancyFixture.HostA);
        Assert.Equal(HttpStatusCode.OK, (await client.LoginAsync(TenancyFixture.AcmeOwnerEmail, TenancyFixture.Password)).StatusCode);
        return client;
    }

    /// <summary>A client with no session and no cookies, exactly what a visitor has.</summary>
    protected HttpClient Guest(string host = TenancyFixture.HostA)
    {
        var http = Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = false,
        });

        return http;
    }

    protected static HttpRequestMessage GuestRequest(HttpMethod method, string host, string path, object? body = null)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Host = host;
        request.Headers.Add("Origin", $"https://{host}");
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return request;
    }

    /// <summary>A product with one variant, active, with stock in the online branch.</summary>
    protected async Task<(Guid ProductId, Guid VariantId, decimal Price)> SellableAsync(
        AuthTestClient owner,
        decimal price = 100m,
        int stock = 5)
    {
        var slug = $"sf-{Guid.NewGuid():N}"[..20];
        var created = await owner.PostJsonAsync("/api/products", new
        {
            nameAr = "منتج",
            slug,
            status = "active",
            options = Array.Empty<object>(),
            variants = new[] { new { sku = "SKU-" + slug, price, isActive = true } },
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var product = await ReadAsync(created);
        var productId = product.GetProperty("id").GetGuid();
        var variantId = product.GetProperty("variants")[0].GetProperty("id").GetGuid();

        var main = await MainBranchAsync(owner);

        // Another test in this collection may have taken the shop offline; a guest can only
        // buy from a branch that is online, so put this one back the way the shop needs it.
        Assert.Equal(
            HttpStatusCode.OK,
            (await owner.PatchJsonAsync($"/api/branches/{main}", new { isOnline = true, safetyReserve = 0 })).StatusCode);

        var receipt = await owner.PostJsonAsync("/api/receipts", new
        {
            branchId = main,
            lines = new[] { new { variantId, quantity = stock } },
        });
        Assert.Equal(HttpStatusCode.Created, receipt.StatusCode);

        return (productId, variantId, price);
    }

    protected async Task<Guid> MainBranchAsync(AuthTestClient owner)
    {
        var branches = await ReadAsync(await owner.GetAsync("/api/branches"));
        foreach (var branch in branches.EnumerateArray())
        {
            if (branch.GetProperty("name").GetString() == "Main")
            {
                return branch.GetProperty("id").GetGuid();
            }
        }

        throw new InvalidOperationException("the tenant has no Main branch");
    }

    protected async Task ZoneAsync(AuthTestClient owner, string governorate = "المنوفية", decimal fee = 30m)
    {
        var response = await owner.PutJsonAsync("/api/store-settings/zones", new { governorate, fee });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    protected async Task EnablePickupAsync(AuthTestClient owner)
    {
        var response = await owner.PatchJsonAsync("/api/store-settings/profile", new { pickupEnabled = true });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    protected static async Task<JsonElement> ReadAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    protected static string UniquePhone()
    {
        // 010, 011, 012 or 015 and eight digits, which is what the shop accepts.
        var digits = Random.Shared.Next(10000000, 99999999);
        return "010" + digits.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }
}
