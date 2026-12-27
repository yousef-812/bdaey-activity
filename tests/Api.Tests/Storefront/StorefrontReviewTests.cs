using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Bdaey.Api.Storefront;
using Bdaey.Api.Tests.Identity;
using Bdaey.Api.Tests.Tenancy;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Xunit;

namespace Bdaey.Api.Tests.Storefront;

/// <summary>
/// What the review found: a guest order that reached into the shop's safety reserve, an order
/// that could be expired after it was paid, a return that landed on whichever branch happened
/// to be online, two settings endpoints whose role had no DELETE, and anonymous text with no
/// ceiling.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class StorefrontReviewTests : StorefrontTestBase
{
    public StorefrontReviewTests(TenancyApiFactory factory, TenancyFixture fixture) : base(factory, fixture)
    {
    }

    [Fact]
    public async Task An_Order_Cannot_Reach_Into_The_Safety_Reserve()
    {
        var owner = await OwnerAsync();
        await ZoneAsync(owner);
        var (_, variantId, _) = await SellableAsync(owner, price: 100m, stock: 5);
        var main = await MainBranchAsync(owner);

        // The shop keeps two back, so three of the five are for sale. The quote already says
        // so; the hold has to agree with it, or the reserve is not a reserve.
        Assert.Equal(
            HttpStatusCode.OK,
            (await owner.PatchJsonAsync($"/api/branches/{main}", new { safetyReserve = 2 })).StatusCode);

        Assert.Equal(HttpStatusCode.Created, (await PlaceAsync(variantId, 3)).StatusCode);

        var refused = await PlaceAsync(variantId, 1);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);

        // And the guest is told the same thing before they try.
        var quote = await Guest().SendAsync(GuestRequest(
            HttpMethod.Post,
            TenancyFixture.HostA,
            "/api/store/cart/quote",
            Body(variantId, quantity: 1)));
        Assert.Equal(HttpStatusCode.OK, quote.StatusCode);
        Assert.False((await ReadAsync(quote)).GetProperty("available").GetBoolean());

        // The reserve is not spent: three units are held, two are still on the shelf.
        Assert.Equal(5L, await ScalarAsync("select on_hand from stock where variant_id = @variant", ("@variant", variantId)));
        Assert.Equal(3L, await ScalarAsync("select reserved from stock where variant_id = @variant", ("@variant", variantId)));
    }

    [Fact]
    public async Task A_Paid_Order_Is_Not_Expired_By_The_Job()
    {
        var owner = await OwnerAsync();
        await ZoneAsync(owner);
        var (_, variantId, _) = await SellableAsync(owner, price: 50m, stock: 3);

        var placed = await PlaceAsync(variantId, 1, paymentMethod: "transfer");
        Assert.Equal(HttpStatusCode.Created, placed.StatusCode);
        var number = (await ReadAsync(placed)).GetProperty("number").GetString()!;
        var orderId = await OrderIdAsync(owner, number);

        // The hold ran out a minute ago, and the shop took the transfer in between: the job
        // must see the payment, not just the clock.
        await ExecAsync(
            "update orders set expires_at = now() - interval '1 minute' where id = @id",
            ("@id", orderId));
        Assert.Equal(
            HttpStatusCode.OK,
            (await owner.PostJsonAsync($"/api/orders/{orderId}/mark-paid")).StatusCode);

        var job = new OrderExpiryJob(Configuration());
        var cancelled = await job.RunAsync(CancellationToken.None);

        Assert.DoesNotContain(orderId, cancelled);
        var detail = await ReadAsync(await owner.GetAsync($"/api/orders/{orderId}"));
        Assert.Equal("paid", detail.GetProperty("paymentStatus").GetString());
        Assert.NotEqual("cancelled", detail.GetProperty("status").GetString());

        // The stock is still held for it, not back on the shelf.
        Assert.Equal(1L, await ScalarAsync("select reserved from stock where variant_id = @variant", ("@variant", variantId)));
    }

    [Fact]
    public async Task A_Cancelled_Order_Cannot_Be_Marked_Paid()
    {
        var owner = await OwnerAsync();
        await ZoneAsync(owner);
        var (_, variantId, _) = await SellableAsync(owner, price: 20m, stock: 2);

        var placed = await PlaceAsync(variantId, 1);
        Assert.Equal(HttpStatusCode.Created, placed.StatusCode);
        var number = (await ReadAsync(placed)).GetProperty("number").GetString()!;
        var orderId = await OrderIdAsync(owner, number);

        Assert.Equal(
            HttpStatusCode.OK,
            (await owner.PostJsonAsync($"/api/orders/{orderId}/cancel")).StatusCode);

        var refused = await owner.PostJsonAsync($"/api/orders/{orderId}/mark-paid");
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);

        var detail = await ReadAsync(await owner.GetAsync($"/api/orders/{orderId}"));
        Assert.Equal("unpaid", detail.GetProperty("paymentStatus").GetString());
    }

    [Fact]
    public async Task A_Return_Goes_Back_To_The_Branch_That_Sold_It()
    {
        var owner = await OwnerAsync();
        await ZoneAsync(owner);
        var (_, variantId, _) = await SellableAsync(owner, price: 40m, stock: 4);
        var main = await MainBranchAsync(owner);

        var placed = await PlaceAsync(variantId, 2);
        Assert.Equal(HttpStatusCode.Created, placed.StatusCode);
        var number = (await ReadAsync(placed)).GetProperty("number").GetString()!;
        var orderId = await OrderIdAsync(owner, number);

        Assert.Equal(HttpStatusCode.OK, (await owner.PostJsonAsync($"/api/orders/{orderId}/confirm")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.PostJsonAsync($"/api/orders/{orderId}/ship")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.PostJsonAsync($"/api/orders/{orderId}/deliver")).StatusCode);
        Assert.Equal(2L, await ScalarAsync("select on_hand from stock where variant_id = @variant", ("@variant", variantId)));

        // A second online branch opens after the sale, and the first one stops taking orders:
        // the return belongs to the shelf the stock left, not to whichever one is online now.
        Assert.Equal(
            HttpStatusCode.OK,
            (await owner.PatchJsonAsync($"/api/branches/{main}", new { isOnline = false })).StatusCode);
        var second = await ReadAsync(await owner.PostJsonAsync(
            "/api/branches", new { name = "Second", isOnline = true, safetyReserve = 0 }));
        var secondId = second.GetProperty("id").GetGuid();

        var returned = await owner.PostJsonAsync($"/api/orders/{orderId}/return", new { sellable = true });
        Assert.Equal(HttpStatusCode.OK, returned.StatusCode);

        Assert.Equal(4L, await ScalarAsync("select on_hand from stock where variant_id = @variant", ("@variant", variantId)));
        Assert.Equal(0L, await ScalarAsync(
            "select coalesce((select on_hand from stock where branch_id = @branch and variant_id = @variant), 0)",
            ("@branch", secondId), ("@variant", variantId)));
    }

    [Fact]
    public async Task The_Shop_Can_Replace_Its_Sections_And_Unblock_A_Phone()
    {
        var owner = await OwnerAsync();

        // Both of these delete a row, and the application's role had no DELETE on either
        // table: the endpoints answered 500 with a permission error.
        var sections = await owner.PutJsonAsync("/api/store-settings/sections", new[]
        {
            new { kind = "grid", source = "best_sellers", title = "جديد", sort = 0, config = (object?)null },
        });
        Assert.Equal(HttpStatusCode.OK, sections.StatusCode);

        var phone = UniquePhone();
        Assert.Equal(
            HttpStatusCode.Created,
            (await owner.PostJsonAsync("/api/store-settings/blocklist", new { phone })).StatusCode);
        Assert.Equal(
            HttpStatusCode.OK,
            (await owner.DeleteAsync($"/api/store-settings/blocklist/{phone}")).StatusCode);
    }

    [Fact]
    public async Task Anonymous_Text_And_Bodies_Are_Capped()
    {
        var owner = await OwnerAsync();
        await ZoneAsync(owner);
        var (_, variantId, _) = await SellableAsync(owner, price: 10m, stock: 3);

        var longName = new string('x', 400);
        var named = await Guest().SendAsync(GuestRequest(
            HttpMethod.Post, TenancyFixture.HostA, "/api/store/orders", Body(variantId, name: longName)));
        Assert.Equal(HttpStatusCode.BadRequest, named.StatusCode);

        var longNote = new string('y', 900);
        var noted = await Guest().SendAsync(GuestRequest(
            HttpMethod.Post, TenancyFixture.HostA, "/api/store/orders", Body(variantId, note: longNote)));
        Assert.Equal(HttpStatusCode.BadRequest, noted.StatusCode);

        // A body far bigger than an order is refused before it is read.
        var huge = new StringContent(
            JsonSerializer.Serialize(Body(variantId, note: new string('z', 20_000))),
            Encoding.UTF8,
            "application/json");
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/store/orders")
        {
            Headers = { Host = TenancyFixture.HostA },
            Content = huge,
        };
        request.Headers.Add("Origin", $"https://{TenancyFixture.HostA}");
        Assert.Equal(
            HttpStatusCode.RequestEntityTooLarge,
            (await Guest().SendAsync(request)).StatusCode);
    }

    // ---- helpers ----

    private async Task<HttpResponseMessage> PlaceAsync(
        Guid variantId, int quantity, string paymentMethod = "cod") =>
        await Guest().SendAsync(GuestRequest(
            HttpMethod.Post, TenancyFixture.HostA, "/api/store/orders",
            Body(variantId, quantity: quantity, paymentMethod: paymentMethod)));

    private static object Body(
        Guid variantId, int quantity = 1, string paymentMethod = "cod", string? name = null, string? note = null) => new
        {
            items = new[] { new { variantId, quantity } },
            fulfilment = "delivery",
            governorate = "المنوفية",
            address = new { street = "شارع 1", city = "شبين الكوم" },
            phone = UniquePhone(),
            name = name ?? "زبون",
            paymentMethod,
            note,
        };

    private async Task<Guid> OrderIdAsync(AuthTestClient owner, string number)
    {
        var orders = await ReadAsync(await owner.GetAsync("/api/orders?limit=200"));
        foreach (var row in orders.GetProperty("items").EnumerateArray())
        {
            if (row.GetProperty("number").GetString() == number)
            {
                return row.GetProperty("id").GetGuid();
            }
        }

        throw new InvalidOperationException($"no order {number}");
    }

    private IConfiguration Configuration() =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Migrations"] = Fixture.OwnerConnectionString,
            })
            .Build();

    /// <summary>Runs one statement as the schema owner with this shop's context set.</summary>
    private async Task ExecAsync(string sql, params (string Name, object Value)[] arguments)
    {
        await using var connection = new NpgsqlConnection(Fixture.OwnerConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        await using (var context = connection.CreateCommand())
        {
            context.Transaction = transaction;
            context.CommandText = "select set_config('app.tenant_id', @tenantId, true)";
            context.Parameters.AddWithValue("@tenantId", TenancyFixture.TenantA.ToString());
            await context.ExecuteNonQueryAsync();
        }

        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (name, value) in arguments)
        {
            command.Parameters.AddWithValue(name, value);
        }

        await command.ExecuteNonQueryAsync();
        await transaction.CommitAsync();
    }

    private async Task<long> ScalarAsync(string sql, params (string Name, object Value)[] arguments)
    {
        await using var connection = new NpgsqlConnection(Fixture.OwnerConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        await using (var context = connection.CreateCommand())
        {
            context.Transaction = transaction;
            context.CommandText = "select set_config('app.tenant_id', @tenantId, true)";
            context.Parameters.AddWithValue("@tenantId", TenancyFixture.TenantA.ToString());
            await context.ExecuteNonQueryAsync();
        }

        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (name, value) in arguments)
        {
            command.Parameters.AddWithValue(name, value);
        }

        var scalar = await command.ExecuteScalarAsync();
        await transaction.CommitAsync();
        return Convert.ToInt64(scalar);
    }
}
