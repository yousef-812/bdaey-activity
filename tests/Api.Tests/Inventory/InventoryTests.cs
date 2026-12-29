using System.Net;
using System.Text.Json;
using Bdaey.Api.Identity;
using Bdaey.Api.Tests.Identity;
using Bdaey.Api.Tests.Tenancy;
using Xunit;

namespace Bdaey.Api.Tests.Inventory;

/// <summary>
/// The inventory over HTTP: branches, receipts, adjustments, reservations, transfers and
/// counts, and the four things that have to hold under concurrency - the ledger equals the
/// balance, the last unit has one winner, a document applies once, and nothing deadlocks.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class InventoryTests : IClassFixture<TenancyApiFactory>
{
    private const string BranchesPath = "/api/branches";
    private const string StockPath = "/api/stock";
    private const string ReceiptsPath = "/api/receipts";
    private const string AdjustmentsPath = "/api/adjustments";
    private const string TransfersPath = "/api/transfers";
    private const string CountsPath = "/api/counts";
    private const string ProductsPath = "/api/products";

    private readonly TenancyApiFactory _factory;
    private readonly TenancyFixture _fixture;

    public InventoryTests(TenancyApiFactory factory, TenancyFixture fixture)
    {
        _factory = factory;
        _fixture = fixture;
    }

    [Fact]
    public async Task A_Shop_Starts_With_Main_And_Only_One_Branch_Can_Be_Online()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);

        var first = await CreateBranchAsync(owner, Unique("shop"), isOnline: true);
        var second = await CreateBranchAsync(owner, Unique("shop"), isOnline: true);

        var branches = await ReadJsonAsync(await owner.GetAsync(BranchesPath));
        var online = branches.EnumerateArray().Where(b => b.GetProperty("isOnline").GetBoolean()).ToList();

        Assert.Single(online);
        Assert.Equal(second, online[0].GetProperty("id").GetGuid());
        Assert.NotEqual(first, second);
    }

    [Fact]
    public async Task A_Receipt_Puts_Stock_On_The_Shelf_And_The_Ledger_Explains_It()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        var branch = await CreateBranchAsync(owner, Unique("store"), isOnline: false);
        var variant = await CreateVariantAsync(owner);

        var receipt = await owner.PostJsonAsync(ReceiptsPath, new
        {
            branchId = branch,
            note = "first delivery",
            lines = new[] { new { variantId = variant, quantity = 12, unitCost = 4.50m } },
        });
        Assert.Equal(HttpStatusCode.Created, receipt.StatusCode);

        var row = await ReadStockRowAsync(owner, branch, variant);
        Assert.Equal(12, row.GetProperty("onHand").GetInt32());
        Assert.Equal(0, row.GetProperty("reserved").GetInt32());

        // The branch's safety reserve is 1, so 11 are available.
        Assert.Equal(11, row.GetProperty("available").GetInt32());

        var movements = await ReadJsonAsync(await owner.GetAsync($"{StockPath}/movements?branchId={branch}"));
        var movement = movements.GetProperty("items")[0];
        Assert.Equal(12, movement.GetProperty("delta").GetInt32());
        Assert.Equal("receive", movement.GetProperty("kind").GetString());

        // The balance is exactly what the movements say.
        Assert.Equal(12, await SumMovementsAsync(branch, variant));
    }

    [Fact]
    public async Task A_Retried_Receipt_With_The_Same_Key_Posts_The_Goods_Once()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        var branch = await CreateBranchAsync(owner, Unique("store"), isOnline: false);
        var variant = await CreateVariantAsync(owner);
        var key = Guid.NewGuid().ToString("N");
        var body = new
        {
            branchId = branch,
            note = "delivery, retried",
            lines = new[] { new { variantId = variant, quantity = 5, unitCost = 2m } },
        };

        var first = await owner.PostJsonAsync(ReceiptsPath, body, idempotencyKey: key);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var firstBody = await ReadJsonAsync(first);
        Assert.False(firstBody.GetProperty("replayed").GetBoolean());

        // The client timed out and retried. Same key, same body: the goods are already in, so
        // the answer is the receipt that was created, marked as a replay and not as a creation.
        var second = await owner.PostJsonAsync(ReceiptsPath, body, idempotencyKey: key);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var secondBody = await ReadJsonAsync(second);
        Assert.Equal(firstBody.GetProperty("id").GetGuid(), secondBody.GetProperty("id").GetGuid());
        Assert.True(secondBody.GetProperty("replayed").GetBoolean());

        var row = await ReadStockRowAsync(owner, branch, variant);
        Assert.Equal(5, row.GetProperty("onHand").GetInt32());
        Assert.Equal(5, await SumMovementsAsync(branch, variant));
    }

    [Fact]
    public async Task The_Same_Key_With_A_Different_Receipt_Is_Refused()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        var branch = await CreateBranchAsync(owner, Unique("store"), isOnline: false);
        var variant = await CreateVariantAsync(owner);
        var key = Guid.NewGuid().ToString("N");

        var first = await owner.PostJsonAsync(ReceiptsPath, new
        {
            branchId = branch,
            note = "delivery",
            lines = new[] { new { variantId = variant, quantity = 5, unitCost = 2m } },
        }, idempotencyKey: key);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        // Same key, different goods. Answering with the first receipt would hide a delivery, so
        // this is refused and says what to do about it.
        var second = await owner.PostJsonAsync(ReceiptsPath, new
        {
            branchId = branch,
            note = "delivery",
            lines = new[] { new { variantId = variant, quantity = 6, unitCost = 2m } },
        }, idempotencyKey: key);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Contains("use a new one", await second.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        var row = await ReadStockRowAsync(owner, branch, variant);
        Assert.Equal(5, row.GetProperty("onHand").GetInt32());
    }

    [Fact]
    public async Task Two_Receipts_With_No_Key_Are_Two_Receipts()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        var branch = await CreateBranchAsync(owner, Unique("store"), isOnline: false);
        var variant = await CreateVariantAsync(owner);
        var body = new
        {
            branchId = branch,
            note = "no key at all",
            lines = new[] { new { variantId = variant, quantity = 2, unitCost = 1m } },
        };

        // A caller that sends no key has asked for no protection, and the behaviour is what it
        // was before any of this existed.
        Assert.Equal(HttpStatusCode.Created, (await owner.PostJsonAsync(ReceiptsPath, body)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await owner.PostJsonAsync(ReceiptsPath, body)).StatusCode);

        var row = await ReadStockRowAsync(owner, branch, variant);
        Assert.Equal(4, row.GetProperty("onHand").GetInt32());
    }

    [Fact]
    public async Task Two_Parallel_Retries_With_One_Key_Create_One_Receipt()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        var branch = await CreateBranchAsync(owner, Unique("store"), isOnline: false);
        var variant = await CreateVariantAsync(owner);
        var key = Guid.NewGuid().ToString("N");
        var body = new
        {
            branchId = branch,
            note = "two clients, one key",
            lines = new[] { new { variantId = variant, quantity = 4, unitCost = 1m } },
        };

        // The unique index settles the race, not a read-then-write: one of these creates and the
        // other replays, and the shelf only moves once.
        var responses = await Task.WhenAll(
            owner.PostJsonAsync(ReceiptsPath, body, idempotencyKey: key),
            owner.PostJsonAsync(ReceiptsPath, body, idempotencyKey: key));

        var bodies = await Task.WhenAll(responses.Select(ReadJsonAsync));
        Assert.Single(bodies.Select(b => b.GetProperty("id").GetGuid()).Distinct());

        var row = await ReadStockRowAsync(owner, branch, variant);
        Assert.Equal(4, row.GetProperty("onHand").GetInt32());
        Assert.Equal(4, await SumMovementsAsync(branch, variant));
    }
    [Fact]
    public async Task An_Adjustment_Needs_A_Reason_And_The_Permission()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        var cashier = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeCashierEmail);
        var branch = await CreateBranchAsync(owner, Unique("store"), isOnline: false);
        var variant = await CreateVariantAsync(owner);

        var withoutNote = await owner.PostJsonAsync(AdjustmentsPath, new { branchId = branch, variantId = variant, delta = -1 });
        Assert.Equal(HttpStatusCode.BadRequest, withoutNote.StatusCode);

        var byCashier = await cashier.PostJsonAsync(
            AdjustmentsPath, new { branchId = branch, variantId = variant, delta = -1, note = "damaged" });
        Assert.Equal(HttpStatusCode.Forbidden, byCashier.StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await cashier.GetAsync($"{StockPath}?branchId={branch}")).StatusCode);

        var tooMuch = await owner.PostJsonAsync(
            AdjustmentsPath, new { branchId = branch, variantId = variant, delta = -5, note = "damaged" });
        Assert.Equal(HttpStatusCode.Conflict, tooMuch.StatusCode);
    }

    [Fact]
    public async Task Two_Parallel_Takes_Of_The_Last_Unit_Leave_Exactly_One_Winner()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        var branch = await CreateBranchAsync(owner, Unique("store"), isOnline: false);
        var variant = await CreateVariantAsync(owner);

        await owner.PostJsonAsync(ReceiptsPath, new
        {
            branchId = branch,
            lines = new[] { new { variantId = variant, quantity = 1 } },
        });

        var first = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        var second = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        Assert.Equal(HttpStatusCode.OK, (await first.LoginAsync(TenancyFixture.AcmeOwnerEmail, TenancyFixture.Password)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await second.LoginAsync(TenancyFixture.AcmeOwnerEmail, TenancyFixture.Password)).StatusCode);

        var takes = await Task.WhenAll(
            first.PostJsonAsync($"{StockPath}/reservations", new { branchId = branch, variantId = variant, quantity = 1 }),
            second.PostJsonAsync($"{StockPath}/reservations", new { branchId = branch, variantId = variant, quantity = 1 }));

        Assert.Single(takes.Where(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Single(takes.Where(r => r.StatusCode == HttpStatusCode.Conflict));

        var row = await ReadStockRowAsync(owner, branch, variant);
        Assert.Equal(1, row.GetProperty("reserved").GetInt32());
    }

    [Fact]
    public async Task Reserved_Never_Exceeds_What_Was_Available()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        var branch = await CreateBranchAsync(owner, Unique("store"), isOnline: false);
        var variant = await CreateVariantAsync(owner);

        await owner.PostJsonAsync(ReceiptsPath, new
        {
            branchId = branch,
            lines = new[] { new { variantId = variant, quantity = 3 } },
        });

        Assert.Equal(
            HttpStatusCode.Created,
            (await owner.PostJsonAsync($"{StockPath}/reservations", new { branchId = branch, variantId = variant, quantity = 2 })).StatusCode);

        var over = await owner.PostJsonAsync($"{StockPath}/reservations", new { branchId = branch, variantId = variant, quantity = 2 });
        Assert.Equal(HttpStatusCode.Conflict, over.StatusCode);

        var row = await ReadStockRowAsync(owner, branch, variant);
        Assert.Equal(2, row.GetProperty("reserved").GetInt32());
        Assert.Equal(0, row.GetProperty("available").GetInt32());
    }

    [Fact]
    public async Task A_Consumed_Reservation_Sells_Once_And_A_Released_One_Returns_The_Stock()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        var branch = await CreateBranchAsync(owner, Unique("store"), isOnline: false);
        var variant = await CreateVariantAsync(owner);

        await owner.PostJsonAsync(ReceiptsPath, new
        {
            branchId = branch,
            lines = new[] { new { variantId = variant, quantity = 5 } },
        });

        var held = await ReadJsonAsync(await owner.PostJsonAsync(
            $"{StockPath}/reservations", new { branchId = branch, variantId = variant, quantity = 2 }));
        var id = held.GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.OK, (await owner.PostJsonAsync($"{StockPath}/reservations/{id}/consume")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostJsonAsync($"{StockPath}/reservations/{id}/consume")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostJsonAsync($"{StockPath}/reservations/{id}/release")).StatusCode);

        var row = await ReadStockRowAsync(owner, branch, variant);
        Assert.Equal(3, row.GetProperty("onHand").GetInt32());
        Assert.Equal(0, row.GetProperty("reserved").GetInt32());
        Assert.Equal(3, await SumMovementsAsync(branch, variant));
    }

    [Fact]
    public async Task A_Transfer_Leaves_One_Branch_And_Arrives_At_The_Other_Once()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        var from = await CreateBranchAsync(owner, Unique("from"), isOnline: false);
        var to = await CreateBranchAsync(owner, Unique("to"), isOnline: false);
        var variant = await CreateVariantAsync(owner);

        await owner.PostJsonAsync(ReceiptsPath, new
        {
            branchId = from,
            lines = new[] { new { variantId = variant, quantity = 4 } },
        });

        var created = await owner.PostJsonAsync(TransfersPath, new
        {
            fromBranchId = from,
            toBranchId = to,
            lines = new[] { new { variantId = variant, quantity = 3 } },
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var transferId = (await ReadJsonAsync(created)).GetProperty("id").GetGuid();

        // Receiving before sending is refused: the goods have not left yet.
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostJsonAsync($"{TransfersPath}/{transferId}/receive")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await owner.PostJsonAsync($"{TransfersPath}/{transferId}/send")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostJsonAsync($"{TransfersPath}/{transferId}/send")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostJsonAsync($"{TransfersPath}/{transferId}/cancel")).StatusCode);

        var inFlight = await ReadStockRowAsync(owner, from, variant);
        Assert.Equal(1, inFlight.GetProperty("onHand").GetInt32());

        Assert.Equal(HttpStatusCode.OK, (await owner.PostJsonAsync($"{TransfersPath}/{transferId}/receive")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostJsonAsync($"{TransfersPath}/{transferId}/receive")).StatusCode);

        var arrived = await ReadStockRowAsync(owner, to, variant);
        Assert.Equal(3, arrived.GetProperty("onHand").GetInt32());
        Assert.Equal(4, await SumMovementsAsync(from, variant) + await SumMovementsAsync(to, variant));
    }

    [Fact]
    public async Task A_Count_Adjusts_By_What_Changed_Since_The_Scan()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        var branch = await CreateBranchAsync(owner, Unique("store"), isOnline: false);
        var variant = await CreateVariantAsync(owner);

        await owner.PostJsonAsync(ReceiptsPath, new
        {
            branchId = branch,
            lines = new[] { new { variantId = variant, quantity = 10 } },
        });

        var created = await owner.PostJsonAsync(CountsPath, new { branchId = branch });
        var countId = (await ReadJsonAsync(created)).GetProperty("id").GetGuid();

        // Counted 8 of the 10 the system believed.
        var scan = await owner.PostJsonAsync($"{CountsPath}/{countId}/scan", new { variantId = variant, counted = 8 });
        Assert.Equal(HttpStatusCode.OK, scan.StatusCode);
        Assert.Equal(-2, (await ReadJsonAsync(scan)).GetProperty("lines")[0].GetProperty("difference").GetInt32());

        // A sale happens between the scan and the apply: the count must not put it back.
        await owner.PostJsonAsync(AdjustmentsPath, new { branchId = branch, variantId = variant, delta = -1, note = "sold" });

        Assert.Equal(HttpStatusCode.OK, (await owner.PostJsonAsync($"{CountsPath}/{countId}/apply")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostJsonAsync($"{CountsPath}/{countId}/apply")).StatusCode);

        var row = await ReadStockRowAsync(owner, branch, variant);
        Assert.Equal(7, row.GetProperty("onHand").GetInt32());
        Assert.Equal(7, await SumMovementsAsync(branch, variant));
    }

    [Fact]
    public async Task Opposite_Order_Multi_Line_Documents_Do_Not_Deadlock()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        var left = await CreateBranchAsync(owner, Unique("left"), isOnline: false);
        var right = await CreateBranchAsync(owner, Unique("right"), isOnline: false);
        var first = await CreateVariantAsync(owner);
        var second = await CreateVariantAsync(owner);

        foreach (var branch in new[] { left, right })
        {
            await owner.PostJsonAsync(ReceiptsPath, new
            {
                branchId = branch,
                lines = new[]
                {
                    new { variantId = first, quantity = 20 },
                    new { variantId = second, quantity = 20 },
                },
            });
        }

        var leftClient = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        var rightClient = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        await leftClient.LoginAsync(TenancyFixture.AcmeOwnerEmail, TenancyFixture.Password);
        await rightClient.LoginAsync(TenancyFixture.AcmeOwnerEmail, TenancyFixture.Password);

        var forward = leftClient.PostJsonAsync(ReceiptsPath, new
        {
            branchId = left,
            lines = new[]
            {
                new { variantId = first, quantity = 1 },
                new { variantId = second, quantity = 1 },
            },
        });

        var backward = rightClient.PostJsonAsync(ReceiptsPath, new
        {
            branchId = right,
            lines = new[]
            {
                new { variantId = second, quantity = 1 },
                new { variantId = first, quantity = 1 },
            },
        });

        var results = await Task.WhenAll(forward, backward);
        Assert.All(results, response => Assert.Equal(HttpStatusCode.Created, response.StatusCode));

        Assert.Equal(21, await SumMovementsAsync(left, first));
        Assert.Equal(21, await SumMovementsAsync(right, second));
    }

    private async Task<Guid> CreateBranchAsync(AuthTestClient owner, string name, bool isOnline)
    {
        var response = await owner.PostJsonAsync(BranchesPath, new { name, isOnline, safetyReserve = 1 });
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
        var productBody = await ReadJsonAsync(await owner.GetAsync($"{ProductsPath}/{product}"));
        return productBody.GetProperty("variants")[0].GetProperty("id").GetGuid();
    }

    private async Task<JsonElement> ReadStockRowAsync(AuthTestClient client, Guid branch, Guid variant)
    {
        var page = await ReadJsonAsync(await client.GetAsync($"{StockPath}?branchId={branch}&variantId={variant}"));
        Assert.Equal(1, page.GetProperty("items").GetArrayLength());
        return page.GetProperty("items")[0];
    }

    /// <summary>The ledger, straight from the database: what the balance must equal.</summary>
    private Task<int> SumMovementsAsync(Guid branch, Guid variant) =>
        TenantDatabase.ScalarAsync<int>(
            _fixture,
            TenancyFixture.TenantA,
            "select coalesce(sum(delta), 0)::int from stock_movements where branch_id = @branch and variant_id = @variant",
            parameters =>
            {
                parameters.AddWithValue("@branch", branch);
                parameters.AddWithValue("@variant", variant);
            });

    private async Task<AuthTestClient> LoginAsync(string host, string email)
    {
        var client = AuthTestClient.Create(_factory, host);
        Assert.Equal(HttpStatusCode.OK, (await client.LoginAsync(email, TenancyFixture.Password)).StatusCode);
        return client;
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..20];
}
