using System.Net;
using Npgsql;
using System.Text.Json;
using Bdaey.Api.Tests.Identity;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Bdaey.Api.Tests.Tenancy;
using Xunit;

namespace Bdaey.Api.Tests.Storefront;

/// <summary>
/// The public shop: what a guest may see, what the server refuses to believe, and what
/// happens when two people want the last one at the same time.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class StorefrontTests : StorefrontTestBase
{
    public StorefrontTests(TenancyApiFactory factory, TenancyFixture fixture) : base(factory, fixture)
    {
    }

    [Fact]
    public async Task The_Anonymous_Payload_Carries_No_Cost_And_No_Stock_Count()
    {
        var owner = await OwnerAsync();
        var (productId, _, _) = await SellableAsync(owner, price: 250m, stock: 7);

        var guest = Guest();
        var home = await guest.SendAsync(GuestRequest(HttpMethod.Get, TenancyFixture.HostA, "/api/store/home"));
        Assert.Equal(HttpStatusCode.OK, home.StatusCode);
        var homeBody = await home.Content.ReadAsStringAsync();
        Assert.DoesNotContain("\"cost\"", homeBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("onHand", homeBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("reserved", homeBody, StringComparison.OrdinalIgnoreCase);

        var product = await guest.SendAsync(GuestRequest(
            HttpMethod.Get, TenancyFixture.HostA, $"/api/store/products/{await SlugOfAsync(owner, productId)}"));
        Assert.Equal(HttpStatusCode.OK, product.StatusCode);
        var productBody = await product.Content.ReadAsStringAsync();
        Assert.DoesNotContain("\"cost\"", productBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("onHand", productBody, StringComparison.OrdinalIgnoreCase);

        // A draft product is not on the shop at all.
        var slug = $"draft-{Guid.NewGuid():N}"[..20];
        Assert.Equal(HttpStatusCode.Created, (await owner.PostJsonAsync("/api/products", new
        {
            nameAr = "مسودة",
            slug,
            status = "draft",
            options = Array.Empty<object>(),
            variants = new[] { new { sku = "SKU-" + slug, price = 10m, isActive = true } },
        })).StatusCode);

        Assert.Equal(
            HttpStatusCode.NotFound,
            (await guest.SendAsync(GuestRequest(HttpMethod.Get, TenancyFixture.HostA, $"/api/store/products/{slug}"))).StatusCode);
    }

    [Fact]
    public async Task A_Shop_That_Has_Never_Opened_Its_Settings_Still_Shows_Its_Name()
    {
        // No store_profile row: this shop has never saved its settings. The heading a guest
        // sees must still be the shop's name rather than nothing at all.
        await using (var connection = new NpgsqlConnection(Fixture.OwnerConnectionString))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = """
                select set_config('app.tenant_id', cast(@tenant as text), true);
                delete from store_profile where tenant_id = @tenant;
                """;
            command.Parameters.AddWithValue("@tenant", TenancyFixture.TenantA);
            await command.ExecuteNonQueryAsync();
        }

        var guest = Guest();
        var home = await guest.SendAsync(GuestRequest(HttpMethod.Get, TenancyFixture.HostA, "/api/store/home"));
        Assert.Equal(HttpStatusCode.OK, home.StatusCode);

        using var body = JsonDocument.Parse(await home.Content.ReadAsStringAsync());
        Assert.Equal("Acme", body.RootElement.GetProperty("profile").GetProperty("name").GetString());
    }

    [Fact]
    public async Task A_Tampered_Price_Is_Ignored_And_A_Retry_Is_One_Order()
    {
        var owner = await OwnerAsync();
        await ZoneAsync(owner);
        var (_, variantId, price) = await SellableAsync(owner, price: 120m, stock: 4);
        var phone = UniquePhone();
        var key = Guid.NewGuid().ToString("N");

        var body = new
        {
            items = new[] { new { variantId, quantity = 2, unitPrice = 1m, price = 1m, total = 1m } },
            fulfilment = "delivery",
            governorate = "المنوفية",
            address = new { street = "شارع 1", city = "شبين الكوم" },
            phone,
            name = "زبون",
            paymentMethod = "cod",
            idempotencyKey = key,
        };

        var guest = Guest();
        var placed = await guest.SendAsync(GuestRequest(HttpMethod.Post, TenancyFixture.HostA, "/api/store/orders", body));
        Assert.Equal(HttpStatusCode.Created, placed.StatusCode);
        var order = await ReadAsync(placed);
        Assert.Equal(price * 2 + 30m, order.GetProperty("total").GetDecimal());
        Assert.Equal(price * 2, order.GetProperty("subtotal").GetDecimal());
        Assert.NotNull(order.GetProperty("trackingToken").GetString());

        // The same request again: the same order, not a second one.
        var retried = await guest.SendAsync(GuestRequest(HttpMethod.Post, TenancyFixture.HostA, "/api/store/orders", body));
        Assert.Equal(HttpStatusCode.Created, retried.StatusCode);
        Assert.Equal(order.GetProperty("number").GetString(), (await ReadAsync(retried)).GetProperty("number").GetString());

        // Other tests in this collection sell through the same shop, so this counts the
        // orders that carry this test's number: a retry is one order, not two.
        var number = order.GetProperty("number").GetString();
        var orders = await ReadAsync(await owner.GetAsync("/api/orders?limit=200"));
        Assert.Equal(
            1,
            orders.GetProperty("items").EnumerateArray()
                .Count(row => row.GetProperty("number").GetString() == number));
    }

    [Fact]
    public async Task The_Last_Unit_Has_Exactly_One_Winner()
    {
        var owner = await OwnerAsync();
        await ZoneAsync(owner);
        var (_, variantId, _) = await SellableAsync(owner, stock: 1);

        var first = Guest();
        var second = Guest();
        var one = new
        {
            items = new[] { new { variantId, quantity = 1 } },
            fulfilment = "delivery",
            governorate = "المنوفية",
            address = new { street = "a" },
            phone = UniquePhone(),
            paymentMethod = "cod",
        };
        var two = new
        {
            items = new[] { new { variantId, quantity = 1 } },
            fulfilment = "delivery",
            governorate = "المنوفية",
            address = new { street = "b" },
            phone = UniquePhone(),
            paymentMethod = "cod",
        };

        var results = await Task.WhenAll(
            first.SendAsync(GuestRequest(HttpMethod.Post, TenancyFixture.HostA, "/api/store/orders", one)),
            second.SendAsync(GuestRequest(HttpMethod.Post, TenancyFixture.HostA, "/api/store/orders", two)));

        Assert.Single(results.Where(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Single(results.Where(r => r.StatusCode == HttpStatusCode.Conflict));

        // Exactly one order exists for the winner, and none for the loser. Other tests in
        // this collection sell through the same shop, so the count is by this order's number.
        var created = results.Single(result => result.StatusCode == HttpStatusCode.Created);
        var number = (await ReadAsync(created)).GetProperty("number").GetString();
        var orders = await ReadAsync(await owner.GetAsync("/api/orders?limit=200"));
        Assert.Equal(
            1,
            orders.GetProperty("items").EnumerateArray()
                .Count(row => row.GetProperty("number").GetString() == number));
    }

    [Fact]
    public async Task Every_Illegal_Transition_Is_A_Conflict()
    {
        var owner = await OwnerAsync();
        await ZoneAsync(owner);
        var (_, variantId, _) = await SellableAsync(owner, stock: 3);

        var guest = Guest();
        var placed = await guest.SendAsync(GuestRequest(HttpMethod.Post, TenancyFixture.HostA, "/api/store/orders", new
        {
            items = new[] { new { variantId, quantity = 1 } },
            fulfilment = "delivery",
            governorate = "المنوفية",
            address = new { street = "a" },
            phone = UniquePhone(),
            paymentMethod = "cod",
        }));
        var orderId = (await ReadAsync(placed)).GetProperty("number").GetString();
        var list = await ReadAsync(await owner.GetAsync("/api/orders"));
        var id = list.GetProperty("items")[0].GetProperty("id").GetGuid();

        // From pending: ship, deliver and return are all illegal.
        foreach (var step in new[] { "ship", "deliver", "return" })
        {
            Assert.Equal(HttpStatusCode.Conflict, (await owner.PostJsonAsync($"/api/orders/{id}/{step}", new { })).StatusCode);
        }

        Assert.Equal(HttpStatusCode.OK, (await owner.PostJsonAsync($"/api/orders/{id}/confirm")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostJsonAsync($"/api/orders/{id}/confirm")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostJsonAsync($"/api/orders/{id}/deliver")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await owner.PostJsonAsync($"/api/orders/{id}/ship")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostJsonAsync($"/api/orders/{id}/cancel")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.PostJsonAsync($"/api/orders/{id}/deliver")).StatusCode);

        var detail = await ReadAsync(await owner.GetAsync($"/api/orders/{id}"));
        Assert.Equal("delivered", detail.GetProperty("status").GetString());
        Assert.Equal("paid", detail.GetProperty("paymentStatus").GetString());
        Assert.NotNull(orderId);
    }

    [Fact]
    public async Task The_Open_Order_Limit_Holds_Under_Parallel_Requests()
    {
        var owner = await OwnerAsync();
        await ZoneAsync(owner);
        var (_, variantId, _) = await SellableAsync(owner, stock: 20);
        var phone = UniquePhone();

        object Body() => new
        {
            items = new[] { new { variantId, quantity = 1 } },
            fulfilment = "delivery",
            governorate = "المنوفية",
            address = new { street = "a" },
            phone,
            paymentMethod = "cod",
        };

        var attempts = Enumerable.Range(0, 6)
            .Select(_ => Guest().SendAsync(GuestRequest(HttpMethod.Post, TenancyFixture.HostA, "/api/store/orders", Body())))
            .ToArray();

        var results = await Task.WhenAll(attempts);
        Assert.Equal(3, results.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(3, results.Count(r => r.StatusCode == HttpStatusCode.Conflict));
    }

    [Fact]
    public async Task A_Blocked_Phone_Cannot_Order()
    {
        var owner = await OwnerAsync();
        await ZoneAsync(owner);
        var (_, variantId, _) = await SellableAsync(owner, stock: 5);
        var phone = UniquePhone();

        Assert.Equal(
            HttpStatusCode.Created,
            (await owner.PostJsonAsync("/api/store-settings/blocklist", new { phone, reason = "unpaid" })).StatusCode);

        var guest = Guest();
        var refused = await guest.SendAsync(GuestRequest(HttpMethod.Post, TenancyFixture.HostA, "/api/store/orders", new
        {
            items = new[] { new { variantId, quantity = 1 } },
            fulfilment = "delivery",
            governorate = "المنوفية",
            address = new { street = "a" },
            phone,
            paymentMethod = "cod",
        }));

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
    }

    [Fact]
    public async Task Tracking_Needs_The_Number_And_The_Token()
    {
        var owner = await OwnerAsync();
        await ZoneAsync(owner);
        var (_, variantId, _) = await SellableAsync(owner, stock: 2);

        var guest = Guest();
        var placed = await guest.SendAsync(GuestRequest(HttpMethod.Post, TenancyFixture.HostA, "/api/store/orders", new
        {
            items = new[] { new { variantId, quantity = 1 } },
            fulfilment = "delivery",
            governorate = "المنوفية",
            address = new { street = "a" },
            phone = UniquePhone(),
            paymentMethod = "cod",
        }));
        var order = await ReadAsync(placed);
        var number = order.GetProperty("number").GetString();
        var token = order.GetProperty("trackingToken").GetString();

        var found = await guest.SendAsync(GuestRequest(
            HttpMethod.Post, TenancyFixture.HostA, "/api/store/orders/track", new { number, token }));
        Assert.Equal(HttpStatusCode.OK, found.StatusCode);
        Assert.Equal(number, (await ReadAsync(found)).GetProperty("number").GetString());

        var guessed = await guest.SendAsync(GuestRequest(
            HttpMethod.Post, TenancyFixture.HostA, "/api/store/orders/track", new { number, token = "not-the-token" }));
        Assert.Equal(HttpStatusCode.NotFound, guessed.StatusCode);
    }

    [Fact]
    public async Task Pickup_Is_Refused_Until_The_Shop_Offers_It()
    {
        var owner = await OwnerAsync();
        var (_, variantId, _) = await SellableAsync(owner, stock: 2);

        var guest = Guest();
        var refused = await guest.SendAsync(GuestRequest(HttpMethod.Post, TenancyFixture.HostA, "/api/store/orders", new
        {
            items = new[] { new { variantId, quantity = 1 } },
            fulfilment = "pickup",
            phone = UniquePhone(),
            paymentMethod = "cod",
        }));
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);

        await EnablePickupAsync(owner);
        var accepted = await guest.SendAsync(GuestRequest(HttpMethod.Post, TenancyFixture.HostA, "/api/store/orders", new
        {
            items = new[] { new { variantId, quantity = 1 } },
            fulfilment = "pickup",
            phone = UniquePhone(),
            paymentMethod = "cod",
        }));
        Assert.Equal(HttpStatusCode.Created, accepted.StatusCode);
        Assert.Equal(0m, (await ReadAsync(accepted)).GetProperty("shippingFee").GetDecimal());
    }

    [Fact]
    public async Task The_Guest_Limit_Answers_429()
    {
        // Its own host with its own limiter budget, on a factory that keeps the real default.
        using var strict = Factory.WithWebHostBuilder(builder =>
            builder.UseSetting("Storefront:QuoteRateLimitPer10Minutes", "2"));

        var http = strict.CreateClient();
        var statuses = new List<HttpStatusCode>();
        for (var attempt = 0; attempt < 4; attempt++)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/api/store/cart/quote");
            request.Headers.Host = "limited.test";
            request.Headers.Add("Origin", "https://limited.test");
            request.Content = System.Net.Http.Json.JsonContent.Create(new { items = Array.Empty<object>() });
            statuses.Add((await http.SendAsync(request)).StatusCode);
        }

        Assert.Contains(HttpStatusCode.TooManyRequests, statuses);
    }

    private async Task<string> SlugOfAsync(AuthTestClient owner, Guid productId)
    {
        var product = await ReadAsync(await owner.GetAsync($"/api/products/{productId}"));
        return product.GetProperty("slug").GetString()!;
    }

    [Fact]
    public async Task The_Guest_Limit_On_Orders_Answers_429()
    {
        // One factory carrying the real limiter at a limit a test can reach: two writes per
        // ten minutes, from one address. The endpoint's own answer to this body is a 400;
        // what this asserts is that the third request never reaches the endpoint at all.
        using var factory = Factory.WithWebHostBuilder(builder =>
            builder.UseSetting("Storefront:OrderRateLimitPer10Minutes", "2"));

        var guest = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = false,
        });

        var body = new
        {
            items = Array.Empty<object>(),
            fulfilment = "delivery",
            phone = UniquePhone(),
            paymentMethod = "cod",
        };

        for (var attempt = 0; attempt < 2; attempt++)
        {
            var allowed = await guest.SendAsync(
                GuestRequest(HttpMethod.Post, TenancyFixture.HostA, "/api/store/orders", body));
            Assert.NotEqual(HttpStatusCode.TooManyRequests, allowed.StatusCode);
        }

        var limited = await guest.SendAsync(
            GuestRequest(HttpMethod.Post, TenancyFixture.HostA, "/api/store/orders", body));
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
    }
}
