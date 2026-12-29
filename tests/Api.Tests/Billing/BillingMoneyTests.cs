using System.Net;
using System.Text.Json;
using Bdaey.Api.Billing;
using Bdaey.Api.Tests.Platform;
using Bdaey.Api.Tests.Tenancy;
using Npgsql;
using Xunit;

namespace Bdaey.Api.Tests.Billing;

/// <summary>
/// The money side of billing: what closes an invoice, what reopens a shop, and what an
/// invoice refuses to be.
///
/// A shop pays by transfer, and a transfer can be one of two. So an invoice is paid when the
/// payments recorded against it add up to its total, not when the last one does. Paying never
/// reopens a shop: read_only is set by hand in the panel, so money arriving must not quietly
/// undo an operator's suspension. What a payment does buy is the period, per service.
///
/// Every test makes its own tenant and its own service, because the price book and the
/// tenants are shared state for the whole run.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class BillingMoneyTests : IClassFixture<TenancyApiFactory>
{
    private const string InvoicesPath = "/api/platform/invoices";
    private const string TenantsPath = "/api/platform/tenants";
    private const string ServicesPath = "/api/platform/services";

    private readonly TenancyApiFactory _factory;
    private readonly TenancyFixture _fixture;

    public BillingMoneyTests(TenancyApiFactory factory, TenancyFixture fixture)
    {
        _factory = factory;
        _fixture = fixture;
    }

    [Fact]
    public async Task Two_Payments_That_Add_Up_Close_The_Invoice_And_Leave_A_Suspended_Shop_Closed()
    {
        var admin = await PlatformAdminSeeder.SignedInAsync(_fixture, _factory, "split-payment");
        var tenantId = await CreateTenantAsync("split");
        var invoiceId = await CreateInvoiceAsync(admin, tenantId, 100m, DateTime.UtcNow.AddDays(-30));
        await SetTenantStatusAsync(tenantId, "read_only");

        // Half of it. The invoice is not paid, and the shop stays closed.
        Assert.Equal(HttpStatusCode.OK, (await PayAsync(admin, invoiceId, 40m)).StatusCode);
        Assert.Equal("open", await InvoiceStatusAsync(invoiceId));
        Assert.Equal("read_only", await TenantStatusAsync(tenantId));

        // The other half closes the invoice. The shop stays closed: an operator suspended it,
        // and money arriving is not a decision about that.
        Assert.Equal(HttpStatusCode.OK, (await PayAsync(admin, invoiceId, 60m)).StatusCode);
        Assert.Equal("paid", await InvoiceStatusAsync(invoiceId));
        Assert.Equal("read_only", await TenantStatusAsync(tenantId));
    }

    [Fact]
    public async Task Paying_Every_Invoice_Leaves_A_Suspended_Shop_Closed()
    {
        var admin = await PlatformAdminSeeder.SignedInAsync(_fixture, _factory, "still-owes");
        var tenantId = await CreateTenantAsync("owes");
        var first = await CreateInvoiceAsync(admin, tenantId, 100m, DateTime.UtcNow.AddDays(-30));
        var second = await CreateInvoiceAsync(admin, tenantId, 250m, DateTime.UtcNow.AddDays(-20));
        await SetTenantStatusAsync(tenantId, "read_only");

        // The first invoice is settled in full, and the shop stays closed.
        Assert.Equal(HttpStatusCode.OK, (await PayAsync(admin, first, 100m)).StatusCode);
        Assert.Equal("paid", await InvoiceStatusAsync(first));
        Assert.Equal("read_only", await TenantStatusAsync(tenantId));

        // The second settles the account. Still closed, for the same reason: nothing but the
        // panel takes a shop out of read_only.
        Assert.Equal(HttpStatusCode.OK, (await PayAsync(admin, second, 250m)).StatusCode);
        Assert.Equal("read_only", await TenantStatusAsync(tenantId));
    }

    [Fact]
    public async Task A_Cycle_Nobody_Sells_Is_Refused_Rather_Than_Billed_Monthly()
    {
        var admin = await PlatformAdminSeeder.SignedInAsync(_fixture, _factory, "bad-cycle");
        var tenantId = await CreateTenantAsync("cycle");
        var code = await NewPricedServiceAsync(admin, 10m, 100m);

        var refused = await admin.PostJsonAsync(
            InvoicesPath,
            new { subjectTenantId = tenantId, serviceCode = code, cycle = "weekly", periodStart = DateTime.UtcNow });

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);

        // The two cycles it does sell still price.
        var monthly = await admin.PostJsonAsync(
            InvoicesPath,
            new { subjectTenantId = tenantId, serviceCode = code, cycle = "monthly", periodStart = DateTime.UtcNow });
        Assert.Equal(HttpStatusCode.Created, monthly.StatusCode);
    }

    [Fact]
    public async Task A_Priced_Invoice_Of_Zero_Is_Refused()
    {
        var admin = await PlatformAdminSeeder.SignedInAsync(_fixture, _factory, "zero-price");
        var tenantId = await CreateTenantAsync("zero");
        var code = await NewPricedServiceAsync(admin, 0m, 0m);

        var refused = await admin.PostJsonAsync(
            InvoicesPath,
            new { subjectTenantId = tenantId, serviceCode = code, cycle = "monthly", periodStart = DateTime.UtcNow });

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
    }

    [Fact]
    public void A_Loss_Month_Splits_Into_Nothing()
    {
        // Neither share of a loss is a claim on money that was never made.
        Assert.Equal((0m, 0m), BillingRules.SplitProfit(-250.75m));
        Assert.Equal((0m, 0m), BillingRules.SplitProfit(0m));

        var (charity, owner) = BillingRules.SplitProfit(100m);
        Assert.Equal(66.66m, owner);
        Assert.Equal(33.34m, charity);
        Assert.Equal(100m, charity + owner);
    }

    // ---- helpers ----

    /// <summary>A tenant of this test's own, so no other test sees its status change.</summary>
    private async Task<Guid> CreateTenantAsync(string prefix)
    {
        var id = Guid.NewGuid();

        await using var connection = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "insert into tenants (id, name, status) values (@id, @name, 'active')";
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@name", $"{prefix} {id:N}");
        await command.ExecuteNonQueryAsync();
        return id;
    }

    private static async Task<Guid> CreateInvoiceAsync(
        PlatformTestClient admin, Guid tenantId, decimal amount, DateTime dueAt)
    {
        var response = await admin.PostJsonAsync(
            InvoicesPath,
            new
            {
                subjectTenantId = tenantId,
                lines = new[] { new { description = "hosting", amount } },
                dueAt,
            });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.GetProperty("id").GetGuid();
    }

    /// <summary>Pays with a reference of its own: a reference is unique across the platform.</summary>
    private static Task<HttpResponseMessage> PayAsync(PlatformTestClient admin, Guid invoiceId, decimal amount) =>
        admin.PostJsonAsync(
            $"{InvoicesPath}/{invoiceId}/payments",
            new { method = "bank_transfer", reference = $"ref-{Guid.NewGuid():N}", amount });

    private async Task<string> InvoiceStatusAsync(Guid invoiceId)
    {
        await using var connection = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "select status from invoices where id = @id";
        command.Parameters.AddWithValue("@id", invoiceId);
        return (string)(await command.ExecuteScalarAsync())!;
    }

    private async Task<string> TenantStatusAsync(Guid tenantId)
    {
        await using var connection = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "select status from tenants where id = @id";
        command.Parameters.AddWithValue("@id", tenantId);
        return (string)(await command.ExecuteScalarAsync())!;
    }

    private async Task SetTenantStatusAsync(Guid tenantId, string status)
    {
        await using var connection = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "update tenants set status = @status where id = @id";
        command.Parameters.AddWithValue("@status", status);
        command.Parameters.AddWithValue("@id", tenantId);
        Assert.Equal(1, await command.ExecuteNonQueryAsync());
    }

    /// <summary>A service of its own, priced from the month we are in: its first price.</summary>
    private async Task<string> NewPricedServiceAsync(PlatformTestClient admin, decimal monthly, decimal yearly)
    {
        var code = $"svc-{Guid.NewGuid():N}"[..16];

        await using (var connection = new NpgsqlConnection(_fixture.PlatformConnectionString))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "insert into services (code, name, is_active) values (@code, 'Money Service', true)";
            command.Parameters.AddWithValue("@code", code);
            await command.ExecuteNonQueryAsync();
        }

        var now = DateTime.UtcNow;
        var priced = await admin.PostJsonAsync(
            $"{ServicesPath}/{code}/prices",
            new
            {
                monthlyPrice = monthly,
                yearlyPrice = yearly,
                effectiveYear = now.Year,
                effectiveMonthOfYear = now.Month,
            });

        Assert.Equal(HttpStatusCode.Created, priced.StatusCode);
        return code;
    }
}
