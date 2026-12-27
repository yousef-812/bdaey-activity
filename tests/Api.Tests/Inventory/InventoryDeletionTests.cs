using System.Net;
using System.Text.Json;
using Bdaey.Api.Identity;
using Bdaey.Api.Tests.Identity;
using Bdaey.Api.Tests.Tenancy;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using Xunit;

namespace Bdaey.Api.Tests.Inventory;

/// <summary>
/// What happens to the stock ledger when a variant goes. The foreign keys from stock,
/// movements, reservations, receipt lines, transfer lines and count lines used to cascade, so
/// deleting a variant erased the record of everything that had happened to it - including
/// through a role that has no DELETE on those tables at all. They refuse now, and the variant
/// stays until someone decides what to do with its history.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class InventoryDeletionTests : IClassFixture<TenancyApiFactory>
{
    private const string BranchesPath = "/api/branches";
    private const string ReceiptsPath = "/api/receipts";
    private const string ProductsPath = "/api/products";
    private const string StockPath = "/api/stock";

    private readonly TenancyApiFactory _factory;
    private readonly TenancyFixture _fixture;

    public InventoryDeletionTests(TenancyApiFactory factory, TenancyFixture fixture)
    {
        _factory = factory;
        _fixture = fixture;
    }

    [Fact]
    public async Task A_Variant_With_Stock_Cannot_Be_Deleted_Outright()
    {
        var owner = await LoginAsync();
        var branch = await CreateBranchAsync(owner);
        var variant = await CreateVariantAsync(owner);

        Assert.Equal(
            HttpStatusCode.Created,
            (await owner.PostJsonAsync(ReceiptsPath, new
            {
                branchId = branch,
                lines = new[] { new { variantId = variant, quantity = 5 } },
            })).StatusCode);

        // The owner can delete a variant - it owns the table - so this is the foreign key
        // speaking, not a missing grant.
        var refused = await DeleteVariantAsync(variant);
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, refused.SqlState);

        // Nothing was taken with it: the stock row and the ledger are both still there.
        Assert.Equal(5, await OnHandAsync(owner, branch, variant));
    }

    private async Task<PostgresException> DeleteVariantAsync(Guid variantId)
    {
        await using var connection = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        await using (var scope = connection.CreateCommand())
        {
            scope.Transaction = transaction;
            scope.CommandText = "select set_config('app.tenant_id', @tenantId, true)";
            scope.Parameters.AddWithValue("@tenantId", TenancyFixture.TenantA.ToString());
            await scope.ExecuteNonQueryAsync();
        }

        await using var delete = connection.CreateCommand();
        delete.Transaction = transaction;
        delete.CommandText = "delete from variants where tenant_id = @tenantId and id = @variant";
        delete.Parameters.AddWithValue("@tenantId", TenancyFixture.TenantA);
        delete.Parameters.AddWithValue("@variant", variantId);

        return await Assert.ThrowsAsync<PostgresException>(() => delete.ExecuteNonQueryAsync());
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
