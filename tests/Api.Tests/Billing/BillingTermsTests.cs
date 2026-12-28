using System.Net;
using System.Text.Json;
using Bdaey.Api.Billing;
using Bdaey.Api.Tests.Identity;
using Bdaey.Api.Tests.Platform;
using Bdaey.Api.Tests.Tenancy;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace Bdaey.Api.Tests.Billing;

/// <summary>
/// The commercial terms over HTTP, and the rule that makes them safe: a version is a row, so
/// setting new terms adds one and an invoice already issued keeps the row it was priced from.
///
/// Every test picks a month no other test writes, because the terms are one shared table for the
/// whole run and a version is never deleted.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class BillingTermsTests : IClassFixture<TenancyApiFactory>
{
    private const string VersionsPath = "/api/platform/billing/versions";

    private readonly TenancyApiFactory _factory;
    private readonly TenancyFixture _fixture;

    public BillingTermsTests(TenancyApiFactory factory, TenancyFixture fixture)
    {
        _factory = factory;
        _fixture = fixture;
    }

    [Fact]
    public async Task The_Terms_Are_Read_As_A_History_And_Written_Only_Forward()
    {
        var admin = await PlatformAdminSeeder.SignedInAsync(_fixture, _factory, "terms");
        var month = FirstOfMonth(DateTime.UtcNow).AddMonths(7);

        // The history is readable and carries the month each row starts in.
        var history = await admin.GetAsync(VersionsPath);
        Assert.Equal(HttpStatusCode.OK, history.StatusCode);
        var rows = JsonDocument.Parse(await history.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(JsonValueKind.Array, rows.ValueKind);

        // A month ahead of us is accepted and comes back with the month on it.
        var created = await admin.PostJsonAsync(VersionsPath, new
        {
            baseMonthlyPrice = 500m,
            commissionRatePercent = 2.5m,
            extraBranchMonthlyPrice = 100m,
            facebookMonthlyPrice = 150m,
            onlineGraceDays = 7,
            offlineGraceDays = 7,
            effectiveYear = month.Year,
            effectiveMonthOfYear = month.Month,
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var body = JsonDocument.Parse(await created.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(
            month.ToString("yyyy-MM-dd"),
            body.GetProperty("version").GetProperty("effectiveMonth").GetString());

        // The same month again is refused: a version is never overwritten.
        var again = await admin.PostJsonAsync(VersionsPath, new
        {
            baseMonthlyPrice = 600m,
            commissionRatePercent = 3m,
            extraBranchMonthlyPrice = 110m,
            facebookMonthlyPrice = 160m,
            onlineGraceDays = 7,
            offlineGraceDays = 7,
            effectiveYear = month.Year,
            effectiveMonthOfYear = month.Month,
        });
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);

        // And a month that has already started is refused: it would rewrite what a shop was
        // already invoiced for.
        var past = FirstOfMonth(DateTime.UtcNow).AddMonths(-1);
        var refused = await admin.PostJsonAsync(VersionsPath, new
        {
            baseMonthlyPrice = 400m,
            commissionRatePercent = 2m,
            extraBranchMonthlyPrice = 90m,
            facebookMonthlyPrice = 140m,
            onlineGraceDays = 7,
            offlineGraceDays = 7,
            effectiveYear = past.Year,
            effectiveMonthOfYear = past.Month,
        });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
    }

    [Fact]
    public async Task New_Terms_Leave_An_Invoice_That_Already_Exists_Alone()
    {
        // A month of its own, so the invoice this test issues is the only one in it.
        var month = FirstOfMonth(DateTime.UtcNow).AddMonths(8);

        InvoiceRunOutcome run;
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            run = await scope.ServiceProvider.GetRequiredService<InvoiceRunStore>()
                .RunAsync(month, CancellationToken.None);
        }

        Assert.True(run.Issued >= 1, $"expected an invoice for {month:yyyy-MM}: issued {run.Issued}");

        var before = await InvoiceRowAsync(month);
        Assert.NotNull(before);

        // New terms from the month after it. The invoice already issued was priced from the
        // version in force for its own month and must still say exactly what it said.
        //
        // The terms store is built the way a maintenance command builds it: it writes the
        // platform's own table, and it is not a request, so it has no platform session to lean
        // on. That is also why this test does not need an administrator.
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Platform"] = _fixture.PlatformConnectionString,
            })
            .Build();
        var terms = new BillingVersionStore(Bdaey.Api.Platform.PlatformDb.ForMaintenance(configuration), TimeProvider.System);
        var result = await terms.CreateVersionAsync(
            month.AddMonths(1), 999m, 9m, 999m, 999m, 0, 0, null, CancellationToken.None);
        Assert.Equal(BillingVersionOutcome.Ok, result.Outcome);

        var after = await InvoiceRowAsync(month);
        Assert.Equal(before!.Value.Version, after!.Value.Version);
        Assert.Equal(before.Value.Total, after.Value.Total);
    }

    /// <summary>The shop's invoice for one month: the version it was priced from and its total.</summary>
    private async Task<(Guid Version, decimal Total)?> InvoiceRowAsync(DateOnly month)
    {
        await using var connection = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            select billing_version_id, total from invoices
            where subject_tenant_id = @tenant and period_month = @month
            """;
        command.Parameters.AddWithValue("@tenant", TenancyFixture.TenantA);
        command.Parameters.AddWithValue("@month", month);

        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
        {
            return null;
        }

        return (reader.GetGuid(0), reader.GetDecimal(1));
    }

    private static DateOnly FirstOfMonth(DateTime now) => new(now.Year, now.Month, 1);
}
