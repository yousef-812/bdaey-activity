using System.Net;
using System.Text.Json;
using Bdaey.Api.Tests.Identity;
using Bdaey.Api.Tests.Platform;
using Bdaey.Api.Tests.Tenancy;
using Npgsql;
using Xunit;

namespace Bdaey.Api.Tests.Billing;

/// <summary>
/// What a service costs, and what a shop is told when it changes.
///
/// A price is a version: a figure and the month it starts in. The price in force on a date is
/// the newest version whose month has started, so an invoice issued for a period is priced from
/// the version that covered that period and never moves afterwards. A month that has already
/// started cannot be priced: that would rewrite what a shop was already told it owed. And the
/// notice is part of the change, not a separate errand - a price that moves without the shop
/// hearing about it is the thing this prevents.
///
/// Every test creates its own service, because a price book is shared state for the whole run.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class BillingPricingTests : IClassFixture<TenancyApiFactory>
{
    private const string ServicesPath = "/api/platform/services";
    private const string InvoicesPath = "/api/platform/invoices";
    private const string NotificationsPath = "/api/platform/notifications";
    private const string TenantsPath = "/api/platform/tenants";
    private const string AccountNotificationsPath = "/api/account/notifications";

    private readonly TenancyApiFactory _factory;
    private readonly TenancyFixture _fixture;

    public BillingPricingTests(TenancyApiFactory factory, TenancyFixture fixture)
    {
        _factory = factory;
        _fixture = fixture;
    }

    [Fact]
    public async Task A_Price_Applies_From_Its_Month_And_Not_Before()
    {
        var admin = await AdminAsync("price-month");
        var code = await NewServiceAsync();
        var thisMonth = FirstOfMonth(DateTime.UtcNow);
        var nextMonth = thisMonth.AddMonths(1);

        // A version for next month is recorded, but nothing is in force yet.
        Assert.Equal(HttpStatusCode.Created, (await PriceAsync(admin, code, 120m, 1200m, nextMonth)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"{ServicesPath}/{code}/price")).StatusCode);

        // So an invoice whose period starts today has no figure to use, and says so.
        var unpriced = await InvoiceAsync(admin, TenancyFixture.TenantA, code, "monthly", DateTime.UtcNow);
        Assert.Equal(HttpStatusCode.BadRequest, unpriced.StatusCode);

        // The current month's version is the one in force.
        Assert.Equal(HttpStatusCode.Created, (await PriceAsync(admin, code, 100m, 1000m, thisMonth)).StatusCode);
        var current = await BodyAsync(await admin.GetAsync($"{ServicesPath}/{code}/price"));
        Assert.Equal(100m, current.GetProperty("monthlyPrice").GetDecimal());
        Assert.Equal(thisMonth.ToString("yyyy-MM-dd"), current.GetProperty("effectiveMonth").GetString());

        // An invoice for this month is priced from it; one for next month from the newer version.
        var now = await InvoiceAsync(admin, TenancyFixture.TenantA, code, "monthly", DateTime.UtcNow);
        Assert.Equal(HttpStatusCode.Created, now.StatusCode);
        Assert.Equal(100m, (await BodyAsync(now)).GetProperty("total").GetDecimal());

        var later = await InvoiceAsync(admin, TenancyFixture.TenantA, code, "monthly", StartOf(nextMonth));
        Assert.Equal(HttpStatusCode.Created, later.StatusCode);
        Assert.Equal(120m, (await BodyAsync(later)).GetProperty("total").GetDecimal());

        // The yearly cycle takes the yearly figure of the same version.
        var yearly = await InvoiceAsync(admin, TenancyFixture.TenantA, code, "yearly", StartOf(nextMonth));
        Assert.Equal(HttpStatusCode.Created, yearly.StatusCode);
        Assert.Equal(1200m, (await BodyAsync(yearly)).GetProperty("total").GetDecimal());

        // And the invoice that was issued for this month still says what it said.
        Assert.Equal(
            100m,
            (await BodyAsync(await admin.GetAsync($"{InvoicesPath}/{(await BodyAsync(now)).GetProperty("id").GetGuid()}"))).GetProperty("total").GetDecimal());
    }

    [Fact]
    public async Task A_Price_For_A_Month_That_Has_Started_Is_Refused()
    {
        var admin = await AdminAsync("price-past");
        var code = await NewServiceAsync();
        var lastMonth = FirstOfMonth(DateTime.UtcNow).AddMonths(-1);

        var refused = await PriceAsync(admin, code, 50m, 500m, lastMonth);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("past_month", (await BodyAsync(refused)).GetProperty("error").GetString());

        // Nothing was recorded: the price book is still empty for this service.
        Assert.Equal(0, (await BodyAsync(await admin.GetAsync($"{ServicesPath}/{code}/prices"))).GetArrayLength());
    }

    [Fact]
    public async Task A_Second_Price_Cannot_Start_In_The_Current_Month()
    {
        var admin = await AdminAsync("current-month");
        var code = await NewServiceAsync();
        var thisMonth = FirstOfMonth(DateTime.UtcNow);
        var nextMonth = thisMonth.AddMonths(1);

        // A service's first price may start in the month we are in: it has never been billed.
        Assert.Equal(HttpStatusCode.Created, (await PriceAsync(admin, code, 10m, 100m, thisMonth)).StatusCode);

        // A change to it may not: that month has already been invoiced at the old price.
        var refused = await PriceAsync(admin, code, 20m, 200m, thisMonth);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("past_month", await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        // The next month is where a change goes.
        Assert.Equal(HttpStatusCode.Created, (await PriceAsync(admin, code, 20m, 200m, nextMonth)).StatusCode);
    }

    [Fact]
    public async Task Two_Prices_For_The_Same_Month_Conflict_And_The_First_One_Stands()
    {
        var admin = await AdminAsync("price-duplicate");
        var code = await NewServiceAsync();
        var nextMonth = FirstOfMonth(DateTime.UtcNow).AddMonths(1);

        Assert.Equal(HttpStatusCode.Created, (await PriceAsync(admin, code, 100m, 1000m, nextMonth)).StatusCode);

        var duplicate = await PriceAsync(admin, code, 90m, 900m, nextMonth);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal("duplicate_month", (await BodyAsync(duplicate)).GetProperty("error").GetString());

        var versions = await BodyAsync(await admin.GetAsync($"{ServicesPath}/{code}/prices"));
        Assert.Equal(1, versions.GetArrayLength());
        Assert.Equal(100m, versions.EnumerateArray().First().GetProperty("monthlyPrice").GetDecimal());
    }

    [Fact]
    public async Task A_Price_For_A_Service_That_Does_Not_Exist_Is_Refused()
    {
        var admin = await AdminAsync("price-unknown");
        var response = await PriceAsync(
            admin, $"missing-{Guid.NewGuid():N}"[..20], 10m, 100m, FirstOfMonth(DateTime.UtcNow));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task The_Change_Tells_Every_Active_Shop_Once()
    {
        var admin = await AdminAsync("price-notice");
        var code = await NewServiceAsync();
        var nextMonth = FirstOfMonth(DateTime.UtcNow).AddMonths(1);

        var created = await PriceAsync(admin, code, 150m, 1500m, nextMonth);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        // The notice is written in the same transaction as the version, so it is there the
        // moment the change is accepted.
        var body = await BodyAsync(created);
        Assert.True(body.GetProperty("notified").GetInt32() >= 1);
        var versionId = body.GetProperty("version").GetProperty("id").GetGuid();

        Assert.Single(await NotificationsForAsync(admin, TenancyFixture.TenantA, "price_change_announced", code));
        Assert.Single(await NotificationsForAsync(admin, TenancyFixture.TenantB, "price_change_announced", code));

        // A shop that is not active is not told.
        Assert.Empty(await NotificationsForAsync(admin, TenancyFixture.TenantSuspended, "price_change_announced", code));

        // The refused second attempt for the same month tells nobody a second time.
        Assert.Equal(HttpStatusCode.Conflict, (await PriceAsync(admin, code, 160m, 1600m, nextMonth)).StatusCode);
        Assert.Single(await NotificationsForAsync(admin, TenancyFixture.TenantA, "price_change_announced", code));
        Assert.Equal(1L, await ReminderOrAnnouncementCountAsync(TenancyFixture.TenantA, versionId));
    }

    [Fact]
    public async Task The_Reminder_For_One_Version_Is_Written_Once_Per_Shop()
    {
        var admin = await AdminAsync("price-reminder");
        var code = await NewServiceAsync();
        var nextMonth = FirstOfMonth(DateTime.UtcNow).AddMonths(1);

        var created = await PriceAsync(admin, code, 90m, 900m, nextMonth);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var versionId = (await BodyAsync(created)).GetProperty("version").GetProperty("id").GetGuid();

        // The reminder the job writes is one row per shop and version, skipped where it exists,
        // so a run that overlaps another one writes nothing twice.
        Assert.Equal(1, await WriteReminderAsync(TenancyFixture.TenantA, versionId, code, nextMonth));
        Assert.Equal(0, await WriteReminderAsync(TenancyFixture.TenantA, versionId, code, nextMonth));

        Assert.Single(await NotificationsForAsync(admin, TenancyFixture.TenantA, "price_change_reminder", code));

        // The shop heard it twice in total: announced now, and reminded once for the month.
        Assert.Equal(2L, await ReminderOrAnnouncementCountAsync(TenancyFixture.TenantA, versionId));
    }

    [Fact]
    public async Task A_Shop_Provisioned_After_The_Change_Pays_The_New_Price_Only_When_Its_Month_Starts()
    {
        var admin = await AdminAsync("price-late-shop");
        var code = await NewServiceAsync();
        var thisMonth = FirstOfMonth(DateTime.UtcNow);
        var nextMonth = thisMonth.AddMonths(1);

        Assert.Equal(HttpStatusCode.Created, (await PriceAsync(admin, code, 70m, 700m, thisMonth)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await PriceAsync(admin, code, 80m, 800m, nextMonth)).StatusCode);

        var host = $"shop-{Guid.NewGuid():N}"[..16] + ".test";
        var provision = await admin.PostJsonAsync(
            TenantsPath, new { name = "Late Shop", host, ownerEmail = $"owner@{host}" });
        Assert.Equal(HttpStatusCode.Created, provision.StatusCode);
        var tenantId = (await BodyAsync(provision)).GetProperty("tenant").GetProperty("id").GetGuid();

        // It was not a shop when the change was announced, so it has no announcement - the
        // reminder is what reaches it, and its first invoice is priced for its own first month.
        Assert.Empty(await NotificationsForAsync(admin, tenantId, "price_change_announced", code));

        var now = await InvoiceAsync(admin, tenantId, code, "monthly", DateTime.UtcNow);
        Assert.Equal(HttpStatusCode.Created, now.StatusCode);
        Assert.Equal(70m, (await BodyAsync(now)).GetProperty("total").GetDecimal());

        var later = await InvoiceAsync(admin, tenantId, code, "monthly", StartOf(nextMonth));
        Assert.Equal(HttpStatusCode.Created, later.StatusCode);
        Assert.Equal(80m, (await BodyAsync(later)).GetProperty("total").GetDecimal());
    }

    [Fact]
    public async Task A_Shop_Reads_Its_Own_Notices_And_Cannot_Touch_Another_Shops()
    {
        var admin = await AdminAsync("price-shop");
        var code = await NewServiceAsync();
        var nextMonth = FirstOfMonth(DateTime.UtcNow).AddMonths(1);
        Assert.Equal(HttpStatusCode.Created, (await PriceAsync(admin, code, 60m, 600m, nextMonth)).StatusCode);

        var acme = await OwnerAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        var mine = await NotificationsForOwnerAsync(acme, code);
        var notification = Assert.Single(mine);
        Assert.Equal(JsonValueKind.Null, notification.GetProperty("readAt").ValueKind);

        var read = await acme.PostJsonAsync(
            $"{AccountNotificationsPath}/{notification.GetProperty("id").GetGuid()}/read",
            body: null,
            withCsrf: true,
            origin: $"https://{TenancyFixture.HostA}");
        Assert.Equal(HttpStatusCode.NoContent, read.StatusCode);

        var reread = Assert.Single(await NotificationsForOwnerAsync(acme, code));
        Assert.NotEqual(JsonValueKind.Null, reread.GetProperty("readAt").ValueKind);

        // The same id from another shop changes nothing and says so.
        var globex = await OwnerAsync(TenancyFixture.HostB, TenancyFixture.GlobexOwnerEmail);
        var stolen = await globex.PostJsonAsync(
            $"{AccountNotificationsPath}/{notification.GetProperty("id").GetGuid()}/read",
            body: null,
            withCsrf: true,
            origin: $"https://{TenancyFixture.HostB}");
        Assert.Equal(HttpStatusCode.NotFound, stolen.StatusCode);
    }

    [Fact]
    public async Task One_Shops_Notice_List_Is_Not_Another_Shops()
    {
        var admin = await AdminAsync("notice-list");
        var code = await NewServiceAsync();
        var nextMonth = FirstOfMonth(DateTime.UtcNow).AddMonths(1);
        Assert.Equal(HttpStatusCode.Created, (await PriceAsync(admin, code, 55m, 550m, nextMonth)).StatusCode);

        var acme = await OwnerAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        var globex = await OwnerAsync(TenancyFixture.HostB, TenancyFixture.GlobexOwnerEmail);

        // The notice is a row per shop, so the same price is two rows with two ids, and
        // neither shop's own list carries the other's: if the account endpoint read the
        // table rather than the shop, each of these would find two.
        var mine = Assert.Single(await NotificationsForOwnerAsync(acme, code));
        var theirs = Assert.Single(await NotificationsForOwnerAsync(globex, code));

        Assert.NotEqual(mine.GetProperty("id").GetGuid(), theirs.GetProperty("id").GetGuid());
        Assert.Equal(TenancyFixture.TenantA, mine.GetProperty("subjectTenantId").GetGuid());
        Assert.Equal(TenancyFixture.TenantB, theirs.GetProperty("subjectTenantId").GetGuid());

        // And a notice only one shop has: the other shop's list is empty, not an error and
        // not a copy of it. The row is written directly so that no second shop is told.
        var onlyGlobex = $"svc-{Guid.NewGuid():N}"[..16];
        await InsertNoticeAsync(TenancyFixture.TenantB, onlyGlobex);
        Assert.Single(await NotificationsForOwnerAsync(globex, onlyGlobex));
        Assert.Empty(await NotificationsForOwnerAsync(acme, onlyGlobex));
    }

    [Fact]
    public async Task The_Application_Role_Has_No_Privilege_On_Notices_At_All()
    {
        var admin = await AdminAsync("notice-grant");
        var code = await NewServiceAsync();
        var nextMonth = FirstOfMonth(DateTime.UtcNow).AddMonths(1);
        Assert.Equal(HttpStatusCode.Created, (await PriceAsync(admin, code, 45m, 450m, nextMonth)).StatusCode);

        await using var connection = new NpgsqlConnection(_fixture.AppConnectionString);
        await connection.OpenAsync();

        // The table is the platform's, and the application role has no privilege on it: a
        // select is refused rather than filtered, so no grant of ours can leak another
        // shop's notice. The account pages read it on the platform connection, which is the
        // only place the filter on the session's tenant runs.
        await using (var select = connection.CreateCommand())
        {
            select.CommandText = "select count(*) from notifications";
            var error = await Assert.ThrowsAsync<PostgresException>(() => select.ExecuteScalarAsync());
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
        }

        await using (var update = connection.CreateCommand())
        {
            update.CommandText = "update notifications set read_at = now() where service_code = @code";
            update.Parameters.AddWithValue("@code", code);
            var error = await Assert.ThrowsAsync<PostgresException>(() => update.ExecuteNonQueryAsync());
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
        }
    }

    // ---- helpers ----

    private Task<PlatformTestClient> AdminAsync(string prefix) =>
        PlatformAdminSeeder.SignedInAsync(_fixture, _factory, prefix);

    private async Task<AuthTestClient> OwnerAsync(string host, string email)
    {
        var owner = AuthTestClient.Create(_factory, host);
        var login = await owner.LoginAsync(email, TenancyFixture.Password);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return owner;
    }

    /// <summary>A service of its own, so a price written here cannot reach another test.</summary>
    private async Task<string> NewServiceAsync()
    {
        var code = $"svc-{Guid.NewGuid():N}"[..16];
        await using var connection = new NpgsqlConnection(_fixture.PlatformConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "insert into services (code, name, is_active) values (@code, 'Test Service', true)";
        command.Parameters.AddWithValue("@code", code);
        await command.ExecuteNonQueryAsync();
        return code;
    }

    private static Task<HttpResponseMessage> PriceAsync(
        PlatformTestClient admin, string code, decimal monthly, decimal yearly, DateOnly month) =>
        admin.PostJsonAsync(
            $"{ServicesPath}/{code}/prices",
            new { monthlyPrice = monthly, yearlyPrice = yearly, effectiveYear = month.Year, effectiveMonthOfYear = month.Month });

    private static Task<HttpResponseMessage> InvoiceAsync(
        PlatformTestClient admin, Guid tenantId, string code, string cycle, DateTime periodStart) =>
        admin.PostJsonAsync(
            InvoicesPath,
            new { subjectTenantId = tenantId, serviceCode = code, cycle, periodStart });

    private static async Task<List<JsonElement>> NotificationsForAsync(
        PlatformTestClient admin, Guid tenantId, string kind, string code)
    {
        var all = await BodyAsync(
            await admin.GetAsync($"{NotificationsPath}?tenantId={tenantId}&kind={kind}"));
        return all.EnumerateArray()
            .Where(item => item.GetProperty("serviceCode").GetString() == code)
            .ToList();
    }

    private static async Task<List<JsonElement>> NotificationsForOwnerAsync(AuthTestClient owner, string code)
    {
        var response = await owner.GetAsync(AccountNotificationsPath);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var all = await BodyAsync(response);
        return all.EnumerateArray()
            .Where(item => item.GetProperty("serviceCode").GetString() == code)
            .ToList();
    }

    private static async Task<JsonElement> BodyAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    /// <summary>One notice for one shop, written the way the platform writes it.</summary>
    private async Task InsertNoticeAsync(Guid tenantId, string code)
    {
        await using var connection = new NpgsqlConnection(_fixture.PlatformConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            insert into notifications (subject_tenant_id, kind, channel, service_code, body)
            values (@tenant, 'price_change_announced', 'in_app', @code, 'a notice only one shop has')
            """;
        command.Parameters.AddWithValue("@tenant", tenantId);
        command.Parameters.AddWithValue("@code", code);
        await command.ExecuteNonQueryAsync();
    }

    private static DateOnly FirstOfMonth(DateTime moment) => new(moment.Year, moment.Month, 1);

    private static DateTime StartOf(DateOnly month) => month.ToDateTime(new TimeOnly(0, 0));

    /// <summary>
    /// Writes one reminder row the way the job does, and reports whether it was written.
    /// A second write for the same shop and version is a no-op, not a second reminder.
    /// </summary>
    private async Task<int> WriteReminderAsync(Guid tenantId, Guid versionId, string code, DateOnly month)
    {
        await using var connection = new NpgsqlConnection(_fixture.PlatformConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            insert into notifications
                (subject_tenant_id, kind, channel, service_code, price_version_id, effective_month, body)
            values (@tenant, 'price_change_reminder', 'in_app', @code, @version, @month, 'test reminder')
            on conflict (subject_tenant_id, kind, price_version_id) do nothing
            """;
        command.Parameters.AddWithValue("@tenant", tenantId);
        command.Parameters.AddWithValue("@code", code);
        command.Parameters.AddWithValue("@version", versionId);
        command.Parameters.AddWithValue("@month", month);
        return await command.ExecuteNonQueryAsync();
    }

    private async Task<long> ReminderOrAnnouncementCountAsync(Guid tenantId, Guid versionId)
    {
        await using var connection = new NpgsqlConnection(_fixture.PlatformConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "select count(*) from notifications where subject_tenant_id = @tenant and price_version_id = @version";
        command.Parameters.AddWithValue("@tenant", tenantId);
        command.Parameters.AddWithValue("@version", versionId);
        return (long)(await command.ExecuteScalarAsync())!;
    }
}
