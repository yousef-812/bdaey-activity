using Bdaey.Api.Billing;
using Bdaey.Api.Tests.Tenancy;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace Bdaey.Api.Tests.Billing;

/// <summary>
/// The invoice follows the subscription, not the calendar: a yearly shop is billed in the month
/// its year runs out, and a cancelled subscription is billed nothing and extended by nothing.
///
/// Each test drives the real run over a run of months, because that is where the rule lives. A
/// test that asserted a field would prove the read, not that the job acts on it.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class BillingCycleTests : IClassFixture<TenancyApiFactory>
{
    private readonly TenancyApiFactory _factory;
    private readonly TenancyFixture _fixture;

    public BillingCycleTests(TenancyApiFactory factory, TenancyFixture fixture)
    {
        _factory = factory;
        _fixture = fixture;
    }

    [Fact]
    public async Task A_Yearly_Subscription_Is_Invoiced_Once_A_Year()
    {
        // A window no other test bills: a year of runs, plus one month past it.
        var first = ThisMonth().AddMonths(14);
        var paidThrough = first.AddYears(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);

        await SetSubscriptionAsync(SubscriptionCycles.Yearly, SubscriptionStatuses.Active, first);
        await SetBaseEntitlementAsync(paidThrough);

        try
        {
            using var scope = _factory.Services.CreateScope();
            var run = scope.ServiceProvider.GetRequiredService<InvoiceRunStore>();

            var billed = new List<DateOnly>();
            for (var i = 0; i <= 12; i++)
            {
                var month = first.AddMonths(i);
                await run.RunAsync(month, CancellationToken.None);
                if (await HasBaseLineAsync(month))
                {
                    billed.Add(month);
                }
            }

            // Thirteen monthly runs over a yearly subscription produce one base invoice, in the
            // month whose end reaches the end of the paid year.
            var month0 = Assert.Single(billed);
            Assert.Equal(first.AddMonths(11), month0);

            // And what that invoice bought is the next year, not the next month.
            var coveredTo = await ScalarAsync<DateTime>(
                "select period_end from entitlements where tenant_id = @tenant and service_code = 'base'",
                ("@tenant", TenancyFixture.TenantA));
            Assert.Equal(
                first.AddMonths(12).AddYears(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
                DateTime.SpecifyKind(coveredTo, DateTimeKind.Utc));
        }
        finally
        {
            await ClearSubscriptionsAsync();
            await RestoreBaseEntitlementAsync();
        }
    }

    [Fact]
    public async Task A_Cancelled_Subscription_Produces_No_Invoice_And_No_Extension()
    {
        var month = ThisMonth().AddMonths(30);
        var periodEnd = month.AddMonths(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);

        await SetSubscriptionAsync(SubscriptionCycles.Monthly, SubscriptionStatuses.Cancelled, month);
        await SetBaseEntitlementAsync(periodEnd);

        try
        {
            using var scope = _factory.Services.CreateScope();
            var run = scope.ServiceProvider.GetRequiredService<InvoiceRunStore>();
            await run.RunAsync(month, CancellationToken.None);

            // No base line on any invoice for the month...
            Assert.False(await HasBaseLineAsync(month));

            // ...and the service was not extended: the period end is the one it went in with.
            var after = await ScalarAsync<DateTime>(
                "select period_end from entitlements where tenant_id = @tenant and service_code = 'base'",
                ("@tenant", TenancyFixture.TenantA));
            Assert.Equal(periodEnd, DateTime.SpecifyKind(after, DateTimeKind.Utc));
        }
        finally
        {
            await ClearSubscriptionsAsync();
            await RestoreBaseEntitlementAsync();
        }
    }

    private async Task<bool> HasBaseLineAsync(DateOnly month) =>
        await ScalarAsync<bool>(
            """
            select exists (
                select 1 from invoices
                where subject_tenant_id = @tenant
                  and period_month = @month
                  and lines::text like '%Base subscription%')
            """,
            ("@tenant", TenancyFixture.TenantA),
            ("@month", month));

    private async Task SetSubscriptionAsync(string cycle, string status, DateOnly firstMonth)
    {
        var start = firstMonth.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        await ExecuteAsync(
            """
            insert into subscriptions (subject_tenant_id, service_code, cycle, status, period_start, period_end)
            values (@tenant, 'base', @cycle, @status, @start, @end)
            """,
            ("@tenant", TenancyFixture.TenantA),
            ("@cycle", cycle),
            ("@status", status),
            ("@start", start),
            ("@end", start.AddYears(1)));
    }

    private Task ClearSubscriptionsAsync() =>
        ExecuteAsync("delete from subscriptions where subject_tenant_id = @tenant", ("@tenant", TenancyFixture.TenantA));

    private Task SetBaseEntitlementAsync(DateTime periodEnd) =>
        ExecuteAsync(
            """
            insert into entitlements (tenant_id, service_code, quantity, state, period_end, expires_at)
            values (@tenant, 'base', 1, 'granted', @periodEnd, @periodEnd)
            on conflict (tenant_id, service_code)
            do update set state = 'granted', period_end = @periodEnd, expires_at = @periodEnd, updated_at = now()
            """,
            ("@tenant", TenancyFixture.TenantA),
            ("@periodEnd", periodEnd));

    private Task RestoreBaseEntitlementAsync()
    {
        var next = ThisMonth().AddMonths(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        return SetBaseEntitlementAsync(next);
    }

    private static DateOnly ThisMonth()
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        return new DateOnly(today.Year, today.Month, 1);
    }

    private async Task ExecuteAsync(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await SetTenantAsync(connection, transaction);
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        await command.ExecuteNonQueryAsync();
        await transaction.CommitAsync();
    }

    private async Task<T> ScalarAsync<T>(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await SetTenantAsync(connection, transaction);
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        var result = await command.ExecuteScalarAsync();
        Assert.NotNull(result);
        return (T)result!;
    }

    private static async Task SetTenantAsync(NpgsqlConnection connection, NpgsqlTransaction transaction)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "select set_config('app.tenant_id', @tid, true)";
        command.Parameters.AddWithValue("@tid", TenancyFixture.TenantA.ToString());
        await command.ExecuteNonQueryAsync();
    }
}
