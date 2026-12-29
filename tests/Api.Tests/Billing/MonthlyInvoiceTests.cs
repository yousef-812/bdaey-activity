using Bdaey.Api.Billing;
using Bdaey.Api.Tests.Tenancy;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace Bdaey.Api.Tests.Billing;

/// <summary>
/// The monthly run, against a real database: the month is invoiced once, the invoice carries the
/// month and the lines the terms produce, a second run of the same month leaves it alone, and a
/// confirmed payment moves each service the invoice billed one period forward.
///
/// These call the store rather than an endpoint on purpose: the admin screens are a later slice,
/// and the rule being tested is the run and the payment, not the surface that triggers them.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class MonthlyInvoiceTests : IClassFixture<TenancyApiFactory>
{
    private readonly TenancyApiFactory _factory;
    private readonly TenancyFixture _fixture;

    public MonthlyInvoiceTests(TenancyApiFactory factory, TenancyFixture fixture)
    {
        _factory = factory;
        _fixture = fixture;
    }

    [Fact]
    public async Task A_Month_Is_Invoiced_Once_And_A_Second_Run_Leaves_It_Alone()
    {
        // A month no other test in this file runs, so the assertions are about this run and not
        // about which test happened to go first.
        var month = ThisMonth().AddMonths(2);
        // The run and the store are scoped services: a test that drives them directly needs a
        // scope of its own, exactly as a request would get one.
        using var scope = _factory.Services.CreateScope();
        var run = scope.ServiceProvider.GetRequiredService<InvoiceRunStore>();

        var first = await run.RunAsync(month, CancellationToken.None);
        var entitlements = await ScalarAsync<int>(
            "select count(*)::int from entitlements where tenant_id = @tenant",
            ("@tenant", TenancyFixture.TenantA));
        Assert.True(
            first.Issued >= 1,
            $"expected at least one invoice for {month:yyyy-MM}: issued {first.Issued}, "
            + $"skipped {first.Skipped}, nothing to bill {first.NothingToBill}, entitlements {entitlements}");
        Assert.Equal(month, first.Month);

        // Every shop in the fixture was invoiced, so a second run has nothing left to do.
        var second = await run.RunAsync(month, CancellationToken.None);
        Assert.Equal(0, second.Issued);
        Assert.True(second.Skipped >= first.Issued, $"skipped {second.Skipped} of {first.Issued}");

        // And the invoice is still there, once, with the month on it.
        var count = await ScalarAsync<int>(
            "select count(*)::int from invoices where subject_tenant_id = @tenant and period_month = @month",
            ("@tenant", TenancyFixture.TenantA), ("@month", month));
        Assert.Equal(1, count);
    }

    [Fact]
    public async Task Two_Runs_Of_The_Same_Month_Cannot_Both_Issue()
    {
        // Two runs standing in for a restart that overlaps the run it replaced: both pass the
        // "is it invoiced yet" check before either has committed, and the database decides.
        // A month no other test in this file runs.
        var month = ThisMonth().AddMonths(6);
        using var firstScope = _factory.Services.CreateScope();
        using var secondScope = _factory.Services.CreateScope();
        var first = firstScope.ServiceProvider.GetRequiredService<InvoiceRunStore>();
        var second = secondScope.ServiceProvider.GetRequiredService<InvoiceRunStore>();

        var runs = await Task.WhenAll(
            Task.Run(() => first.RunAsync(month, CancellationToken.None)),
            Task.Run(() => second.RunAsync(month, CancellationToken.None)));

        // One of them issued this shop's invoice and the other found it taken.
        var count = await ScalarAsync<int>(
            "select count(*)::int from invoices where subject_tenant_id = @tenant and period_month = @month",
            ("@tenant", TenancyFixture.TenantA), ("@month", month));
        Assert.Equal(1, count);

        // And across every shop: the rows are exactly what the two runs between them said they
        // issued, so the run that lost the race did not report an invoice it did not write.
        var rows = await ScalarAsync<int>(
            "select count(*)::int from invoices where period_month = @month", ("@month", month));
        Assert.Equal(rows, runs.Sum(run => run.Issued));
    }

    [Fact]
    public async Task The_Invoice_Bills_The_Terms_And_The_Month_Net()
    {
        var month = ThisMonth();
        using (var scope = _factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<InvoiceRunStore>().RunAsync(month, CancellationToken.None);
        }

        var lines = await ScalarAsync<string>(
            "select lines::text from invoices where subject_tenant_id = @tenant and period_month = @month",
            ("@tenant", TenancyFixture.TenantA), ("@month", month));

        Assert.True(
            lines.Contains("\"ServiceCode\": \"base\"", StringComparison.Ordinal),
            $"the base line carries no service code: {lines}");

        // The base line is the price in force, not a number written into the code.
        var price = await ScalarAsync<decimal>(
            """
            select base_monthly_price from billing_versions
            where effective_month <= @month order by effective_month desc limit 1
            """,
            ("@month", month));
        Assert.Contains(price.ToString("0.00"), lines, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_Confirmed_Payment_Moves_Each_Billed_Service_One_Period_Forward()
    {
        var month = ThisMonth();
        using (var scope = _factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<InvoiceRunStore>().RunAsync(month, CancellationToken.None);
        }

        var invoice = await RowAsync(
            "select id, total from invoices where subject_tenant_id = @tenant and period_month = @month",
            ("@tenant", TenancyFixture.TenantA), ("@month", month));
        Assert.NotNull(invoice);

        // payments.confirmed_by records who confirmed and carries no foreign key, and this
        // fixture seeds no administrator: the id only has to be stable for the assertion.
        var adminId = Guid.NewGuid();
        // The store is built the way a maintenance command builds it: there is no request, so
        // there is no platform session, and PlatformDb falls back to the platform connection
        // string. That is the path the monthly job and the payment confirmation really take
        // outside a request, and it is what this test is exercising.
        var billing = new BillingStore(new Bdaey.Api.Platform.PlatformDb(
            null, _factory.Services.GetRequiredService<IConfiguration>()));

        var outcome = await billing.ConfirmPaymentAsync(
            invoice!.Value.Id, PaymentMethods.Cash, $"monthly-{Guid.NewGuid():N}", invoice.Value.Total,
            adminId, CancellationToken.None);
        Assert.Equal(PaymentResult.Ok, outcome.Result);

        // The period the money bought: the first day after the month the invoice was for.
        var periodEnd = month.AddMonths(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var baseEnd = await ScalarAsync<DateTime>(
            "select period_end from entitlements where tenant_id = @tenant and service_code = 'base'",
            ("@tenant", TenancyFixture.TenantA));
        Assert.Equal(periodEnd, baseEnd);

        // The expiry is that date plus the service's own grace, which the invoice froze.
        var grace = await ScalarAsync<int>(
            "select coalesce(grace_days, 0) from entitlements where tenant_id = @tenant and service_code = 'base'",
            ("@tenant", TenancyFixture.TenantA));
        var expiresAt = await ScalarAsync<DateTime>(
            "select expires_at from entitlements where tenant_id = @tenant and service_code = 'base'",
            ("@tenant", TenancyFixture.TenantA));
        Assert.Equal(periodEnd.AddDays(grace), expiresAt);
    }

    [Fact]
    public async Task A_Late_Due_Date_Does_Not_Move_The_Expiry()
    {
        // The grace runs from the renewal date, not from the day the money is asked for. An
        // invoice issued with a due date three weeks after the period ends must not hand the
        // shop three extra weeks of service: the expiry is period end plus the grace, full stop.
        var month = ThisMonth().AddMonths(1);
        var periodEnd = month.AddMonths(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);

        using (var scope = _factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<InvoiceRunStore>()
                .RunAsync(month, CancellationToken.None, dueAt: periodEnd.AddDays(21));
        }

        try
        {
            var dueAt = await ScalarAsync<DateTime>(
                "select due_at from invoices where subject_tenant_id = @tenant and period_month = @month",
                ("@tenant", TenancyFixture.TenantA), ("@month", month));
            Assert.True(dueAt > periodEnd, $"the invoice was due {dueAt:o}, after the period end {periodEnd:o}");

            var grace = await ScalarAsync<int>(
                "select coalesce(grace_days, 0) from entitlements where tenant_id = @tenant and service_code = 'base'",
                ("@tenant", TenancyFixture.TenantA));
            var expiresAt = await ScalarAsync<DateTime>(
                "select expires_at from entitlements where tenant_id = @tenant and service_code = 'base'",
                ("@tenant", TenancyFixture.TenantA));

            Assert.Equal(periodEnd.AddDays(grace), expiresAt);
        }
        finally
        {
            // The entitlement is shared with every other test in the collection, so it goes back
            // to the undated grant the fixture provisions.
            await ExecuteAsync(
                "update entitlements set period_end = null, expires_at = null, grace_days = null where tenant_id = @tenant",
                ("@tenant", TenancyFixture.TenantA));
        }
    }

    [Fact]
    public async Task The_Extra_Branch_Line_Bills_The_Branches_That_Exist_Not_The_Permission()
    {
        // Its own shop, and months no other test bills. The fixture's tenants are written by
        // tests that run at the same time as this one, and a branch count is exactly the kind
        // of thing two tests must not share: a branch this test opens would take an allowance
        // from a shop another test is opening branches on.
        var shop = Guid.NewGuid();
        var months = Enumerable.Range(30, 4).Select(offset => ThisMonth().AddMonths(-offset)).ToArray();

        await ExecuteForAsync(
            shop,
            "insert into tenants (id, name, status) values (@shop, 'Branch Co', 'active')",
            ("@shop", shop));

        // The terms for those months, with the numbers the assertions below read.
        foreach (var month in months)
        {
            await ExecuteAsync(
                """
                insert into billing_versions (effective_month, base_monthly_price, commission_rate_percent,
                                              extra_branch_monthly_price, facebook_monthly_price,
                                              online_grace_days, offline_grace_days)
                values (@month, 400.00, 2.00, 100.00, 500.00, 10, 20)
                on conflict (effective_month) do nothing
                """,
                ("@month", month));
        }

        // The base subscription, so the month is invoiced at all, and permission for five
        // branches, so the extra-branch line has something to be measured against.
        await ExecuteForAsync(
            shop,
            """
            insert into entitlements (tenant_id, service_code, quantity, state)
            values (@shop, 'base', 1, 'granted'), (@shop, 'branches', 5, 'granted')
            on conflict (tenant_id, service_code)
            do update set quantity = excluded.quantity, state = 'granted', updated_at = now()
            """,
            ("@shop", shop));

        await AddBranchAsync(shop, "one");
        await AddBranchAsync(shop, "two");

        // Two open branches with permission for five: the permission costs nothing.
        await RunAsync(months[0]);
        Assert.DoesNotContain("offline branch", await LinesForAsync(shop, months[0]), StringComparison.Ordinal);

        // A third branch is billed at the version's price.
        var third = await AddBranchAsync(shop, "three");
        await RunAsync(months[1]);
        Assert.Contains("offline branch", await LinesForAsync(shop, months[1]), StringComparison.Ordinal);
        Assert.Contains("100.00", await LinesForAsync(shop, months[1]), StringComparison.Ordinal);

        // Five branches: three beyond the included two.
        await AddBranchAsync(shop, "four");
        await AddBranchAsync(shop, "five");
        await RunAsync(months[2]);
        Assert.Contains("300.00", await LinesForAsync(shop, months[2]), StringComparison.Ordinal);

        // The shop closes three of them, so it is back to two and pays nothing extra.
        await CloseBranchesAsync(shop);
        await AddBranchAsync(shop, "one");
        await AddBranchAsync(shop, "two");
        await ExecuteForAsync(shop, "update branches set is_active = false where id = @id", ("@id", third));

        await RunAsync(months[3]);
        Assert.DoesNotContain("offline branch", await LinesForAsync(shop, months[3]), StringComparison.Ordinal);
    }

    private async Task<Guid> AddBranchAsync(Guid shop, string name)
    {
        var id = Guid.NewGuid();
        await ExecuteForAsync(
            shop,
            """
            insert into branches (tenant_id, id, name, is_active, is_online, safety_reserve)
            values (@shop, @id, @name, true, false, 0)
            """,
            ("@shop", shop),
            ("@id", id),
            ("@name", name + "-" + id.ToString("N")[..6]));

        return id;
    }

    private Task CloseBranchesAsync(Guid shop) =>
        ExecuteForAsync(
            shop,
            "update branches set is_active = false where tenant_id = @shop and is_online = false",
            ("@shop", shop));

    private Task RunAsync(DateOnly month)
    {
        using var scope = _factory.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<InvoiceRunStore>().RunAsync(month, CancellationToken.None);
    }

    private Task<string> LinesForAsync(Guid shop, DateOnly month) =>
        ScalarForAsync<string>(
            shop,
            "select lines::text from invoices where subject_tenant_id = @tenant and period_month = @month",
            ("@tenant", shop),
            ("@month", month));

    /// <summary>
    /// Runs one statement with the tenant's own context set, for the tables that are under row
    /// level security: a branch belongs to the shop whose context the connection carries, so a
    /// test that opens one has to say which shop it is.
    /// </summary>
    private async Task ExecuteForAsync(Guid tenant, string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await SetTenantForAsync(connection, transaction, tenant);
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

    private async Task<T> ScalarForAsync<T>(Guid tenant, string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await SetTenantForAsync(connection, transaction, tenant);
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

    private static async Task SetTenantForAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid tenant)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "select set_config('app.tenant_id', @tid, true)";
        command.Parameters.AddWithValue("@tid", tenant.ToString());
        await command.ExecuteNonQueryAsync();
    }

    private static async Task SetTenantAsync(NpgsqlConnection connection, NpgsqlTransaction transaction)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "select set_config('app.tenant_id', @tid, true)";
        command.Parameters.AddWithValue("@tid", TenancyFixture.TenantA.ToString());
        await command.ExecuteNonQueryAsync();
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

    /// <summary>
    /// Reads through the owner connection with the tenant's own context set. entitlements and
    /// sales_ledger are under FORCE row level security, and the owner is subject to it too: a
    /// read without the context sees nothing, and a test that sees nothing asserts nothing.
    /// Every query in this file is about the one tenant, so the context is set here.
    /// </summary>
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

    private async Task<(Guid Id, decimal Total)?> RowAsync(string sql, params (string Name, object Value)[] parameters)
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

        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
        {
            return null;
        }

        return (reader.GetGuid(0), reader.GetDecimal(1));
    }
}
