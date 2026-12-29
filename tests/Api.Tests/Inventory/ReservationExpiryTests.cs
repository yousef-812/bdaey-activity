using System.Net;
using Bdaey.Api.Inventory;
using Bdaey.Api.Tenancy;
using Bdaey.Api.Tests.Identity;
using Bdaey.Api.Tests.Tenancy;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Xunit;

namespace Bdaey.Api.Tests.Inventory;

/// <summary>
/// The reservation sweep, run the way the container runs it: a maintenance command with the
/// owner's connection, in Production, crossing tenants. A hold that has run out is released and
/// the stock it was holding is available again; nothing else is touched.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class ReservationExpiryTests : IClassFixture<TenancyApiFactory>
{
    private readonly TenancyApiFactory _factory;
    private readonly TenancyFixture _fixture;

    public ReservationExpiryTests(TenancyApiFactory factory, TenancyFixture fixture)
    {
        _factory = factory;
        _fixture = fixture;
    }

    [Fact]
    public async Task An_Expired_Hold_Is_Released_And_A_Live_Or_Consumed_One_Is_Not()
    {
        var owner = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        Assert.Equal(
            HttpStatusCode.OK,
            (await owner.LoginAsync(TenancyFixture.AcmeOwnerEmail, TenancyFixture.Password)).StatusCode);

        var branch = await CreateBranchAsync(owner);
        var variant = await CreateVariantAsync(owner);
        await ReceiveAsync(owner, branch, variant, 10);

        var now = DateTime.UtcNow;

        // Three holds on the same shelf: one that ran out a minute ago, one that runs out in an
        // hour, and one that ran out but was consumed, which the sweep must leave alone.
        var expired = await InsertReservationAsync(branch, variant, 3, "held", now.AddMinutes(-1));
        var live = await InsertReservationAsync(branch, variant, 2, "held", now.AddHours(1));
        var consumed = await InsertReservationAsync(branch, variant, 4, "consumed", now.AddMinutes(-30));

        await SetReservedAsync(branch, variant, 9);

        var output = new StringWriter();
        var exit = await MaintenanceCli.TryRunAsync(
            ["expire-reservations"], Configuration(), new ProductionEnvironment(), TextReader.Null, output);

        Assert.Equal(0, exit);
        Assert.Contains("Released 1 expired reservation(s); 0 left held", output.ToString(), StringComparison.Ordinal);

        Assert.Equal("released", await StatusOfAsync(expired));
        Assert.Equal("held", await StatusOfAsync(live));
        Assert.Equal("consumed", await StatusOfAsync(consumed));

        // Only the expired hold's quantity came off the reserved count.
        Assert.Equal(6, await ReservedAsync(branch, variant));

        // Running it again finds nothing: the same hold cannot be released twice.
        var again = new StringWriter();
        Assert.Equal(
            0,
            await MaintenanceCli.TryRunAsync(
                ["expire-reservations"], Configuration(), new ProductionEnvironment(), TextReader.Null, again));
        Assert.Contains("Released 0 expired reservation(s)", again.ToString(), StringComparison.Ordinal);
        Assert.Equal(6, await ReservedAsync(branch, variant));
    }

    // ---- helpers ----

    private IConfiguration Configuration() =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Migrations"] = _fixture.OwnerConnectionString,
            })
            .Build();

    private async Task<Guid> CreateBranchAsync(AuthTestClient owner)
    {
        var name = "sweep-" + Guid.NewGuid().ToString("N")[..8];
        var response = await owner.PostJsonAsync(
            "/api/branches", new { name, isOnline = false, safetyReserve = 0 });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ReadAsync(response)).GetProperty("id").GetGuid();
    }

    private async Task<Guid> CreateVariantAsync(AuthTestClient owner)
    {
        var slug = "sweep-" + Guid.NewGuid().ToString("N")[..8];
        var response = await owner.PostJsonAsync("/api/products", new
        {
            nameAr = "منتج",
            slug,
            options = Array.Empty<object>(),
            variants = new[] { new { sku = "SKU-" + slug, price = 10m, isActive = true } },
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var productId = (await ReadAsync(response)).GetProperty("id").GetGuid();
        var variants = await ReadAsync(await owner.GetAsync($"/api/products/{productId}"));
        return variants.GetProperty("variants")[0].GetProperty("id").GetGuid();
    }

    private async Task ReceiveAsync(AuthTestClient owner, Guid branch, Guid variant, int quantity)
    {
        var response = await owner.PostJsonAsync("/api/receipts", new
        {
            branchId = branch,
            lines = new[] { new { variantId = variant, quantity, unitCost = 1m } },
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    private async Task<Guid> InsertReservationAsync(
        Guid branch, Guid variant, int quantity, string status, DateTime expiresAt)
    {
        await using var connection = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await connection.OpenAsync();

        await using var command = connection.CreateCommand();
        command.CommandText = """
            select set_config('app.tenant_id', cast(@tenant as text), true);
            insert into reservations (tenant_id, id, branch_id, variant_id, quantity, status, expires_at)
            values (@tenant, @id, @branch, @variant, @quantity, @status, @expiresAt)
            returning id
            """;
        var id = Guid.NewGuid();
        command.Parameters.AddWithValue("@tenant", TenancyFixture.TenantA);
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@branch", branch);
        command.Parameters.AddWithValue("@variant", variant);
        command.Parameters.AddWithValue("@quantity", quantity);
        command.Parameters.AddWithValue("@status", status);
        command.Parameters.AddWithValue("@expiresAt", expiresAt);
        await command.ExecuteNonQueryAsync();

        return id;
    }

    private async Task SetReservedAsync(Guid branch, Guid variant, int reserved)
    {
        await using var connection = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await connection.OpenAsync();

        await using var command = connection.CreateCommand();
        command.CommandText = """
            select set_config('app.tenant_id', cast(@tenant as text), true);
            update stock set reserved = @reserved, updated_at = now()
            where tenant_id = @tenant and branch_id = @branch and variant_id = @variant
            """;
        command.Parameters.AddWithValue("@tenant", TenancyFixture.TenantA);
        command.Parameters.AddWithValue("@branch", branch);
        command.Parameters.AddWithValue("@variant", variant);
        command.Parameters.AddWithValue("@reserved", reserved);
        await command.ExecuteNonQueryAsync();
    }

    private Task<string> StatusOfAsync(Guid reservationId) =>
        ScalarAsync<string>("select status from reservations where id = @id", reservationId);

    private Task<int> ReservedAsync(Guid branch, Guid variant) =>
        ScalarAsync<int>(
            """
            select reserved from stock
            where tenant_id = @tenant and branch_id = @branch and variant_id = @variant
            """,
            null, branch, variant);

    private async Task<T> ScalarAsync<T>(string sql, Guid? id, Guid? branch = null, Guid? variant = null)
    {
        await using var connection = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await connection.OpenAsync();

        // Both tables are under FORCE row level security, so even the owner reads nothing
        // without the tenant context set on the same connection first.
        await using (var context = connection.CreateCommand())
        {
            // Session scoped, not transaction scoped: this connection runs the read as its own
            // implicit transaction, and a local setting would be gone by then.
            context.CommandText = "select set_config('app.tenant_id', cast(@tenant as text), false)";
            context.Parameters.AddWithValue("@tenant", TenancyFixture.TenantA);
            await context.ExecuteNonQueryAsync();
        }

        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("@tenant", TenancyFixture.TenantA);

        if (id is not null)
        {
            command.Parameters.AddWithValue("@id", id.Value);
        }

        if (branch is not null)
        {
            command.Parameters.AddWithValue("@branch", branch.Value);
        }

        if (variant is not null)
        {
            command.Parameters.AddWithValue("@variant", variant.Value);
        }

        var value = await command.ExecuteScalarAsync();
        return value is null or DBNull ? default! : (T)value;
    }

    private static async Task<System.Text.Json.JsonElement> ReadAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        return System.Text.Json.JsonDocument.Parse(text).RootElement.Clone();
    }

    /// <summary>The command runs in a container, so the environment is explicit.</summary>
    private sealed class ProductionEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Production;

        public string ApplicationName { get; set; } = "Bdaey.Api.Tests";

        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
