using Bdaey.Api.Tenancy;
using Bdaey.Api.Tests.Tenancy;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Xunit;

namespace Bdaey.Api.Tests.Deployment;

/// <summary>
/// The two billing jobs are maintenance commands, not hosted services, so a deployment has
/// to call them: the production compose runs them daily beside the purge. This is those
/// commands, run the way the container runs them - a Production environment and the owner's
/// and platform's connection strings - and each has to do its work and only its work.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class BillingJobsUnderProductionTests : IClassFixture<TenancyFixture>
{
    private readonly TenancyFixture _fixture;

    public BillingJobsUnderProductionTests(TenancyFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task The_Overdue_Command_Reminds_Once_And_Puts_A_Shop_Past_Its_Grace_Read_Only()
    {
        var tenantId = await CreateTenantAsync("overdue");
        await SeedInvoiceAsync(tenantId, total: 100m, dueDaysAgo: 30);

        var output = new StringWriter();
        var exit = await MaintenanceCli.TryRunAsync(
            ["overdue"], Configuration(), new ProductionEnvironment(), TextReader.Null, output);

        Assert.Equal(0, exit);
        Assert.Contains("Reminded", output.ToString(), StringComparison.Ordinal);
        Assert.Equal("read_only", await TenantStatusAsync(tenantId));
        Assert.True(await InvoiceRemindedAsync(tenantId));

        // A second run finds nothing new to remind and nothing new to demote.
        var again = new StringWriter();
        Assert.Equal(
            0,
            await MaintenanceCli.TryRunAsync(
                ["overdue"], Configuration(), new ProductionEnvironment(), TextReader.Null, again));
        Assert.Contains("0 shop(s) now read only", again.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_Price_Notices_Command_Tells_Every_Active_Shop_Once()
    {
        var tenantId = await CreateTenantAsync("notices");
        var code = await SeedPriceForNextMonthAsync();

        var first = new StringWriter();
        var exit = await MaintenanceCli.TryRunAsync(
            ["price-notices"], Configuration(), new ProductionEnvironment(), TextReader.Null, first);

        Assert.Equal(0, exit);
        Assert.Contains("Sent", first.ToString(), StringComparison.Ordinal);
        Assert.True(await NoticeCountAsync(tenantId, code) >= 1);

        // The notice is written once per shop and version, so a second run writes nothing.
        var second = new StringWriter();
        Assert.Equal(
            0,
            await MaintenanceCli.TryRunAsync(
                ["price-notices"], Configuration(), new ProductionEnvironment(), TextReader.Null, second));
        Assert.Contains("Sent 0", second.ToString(), StringComparison.Ordinal);
    }

    // ---- helpers ----

    private IConfiguration Configuration() =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Migrations"] = _fixture.OwnerConnectionString,
                ["ConnectionStrings:Platform"] = _fixture.PlatformConnectionString,
            })
            .Build();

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

    private async Task SeedInvoiceAsync(Guid tenantId, decimal total, int dueDaysAgo)
    {
        await using var connection = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            insert into invoices (number, subject_tenant_id, lines, total, due_at, status)
            values (@number, @tenant, '[]'::jsonb, @total, now() - make_interval(days => @days), 'open')
            """;
        command.Parameters.AddWithValue("@number", $"JOB-{Guid.NewGuid():N}"[..20]);
        command.Parameters.AddWithValue("@tenant", tenantId);
        command.Parameters.AddWithValue("@total", total);
        command.Parameters.AddWithValue("@days", dueDaysAgo);
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>A service with one price, for the month after this one, so it is reminded.</summary>
    private async Task<string> SeedPriceForNextMonthAsync()
    {
        var code = $"svc-{Guid.NewGuid():N}"[..16];
        var nextMonth = DateTime.UtcNow.AddMonths(1);
        var month = new DateOnly(nextMonth.Year, nextMonth.Month, 1);

        await using var connection = new NpgsqlConnection(_fixture.PlatformConnectionString);
        await connection.OpenAsync();

        await using (var service = connection.CreateCommand())
        {
            service.CommandText = "insert into services (code, name, is_active) values (@code, 'Notice Service', true)";
            service.Parameters.AddWithValue("@code", code);
            await service.ExecuteNonQueryAsync();
        }

        await using (var price = connection.CreateCommand())
        {
            price.CommandText = """
                insert into service_prices (service_code, monthly_price, yearly_price, effective_month)
                values (@code, 20, 200, @month)
                """;
            price.Parameters.AddWithValue("@code", code);
            price.Parameters.AddWithValue("@month", month);
            await price.ExecuteNonQueryAsync();
        }

        return code;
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

    private async Task<bool> InvoiceRemindedAsync(Guid tenantId)
    {
        await using var connection = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "select bool_or(reminded_at is not null) from invoices where subject_tenant_id = @tenant";
        command.Parameters.AddWithValue("@tenant", tenantId);
        return (bool)(await command.ExecuteScalarAsync())!;
    }

    private async Task<long> NoticeCountAsync(Guid tenantId, string code)
    {
        await using var connection = new NpgsqlConnection(_fixture.PlatformConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText =
            "select count(*) from notifications where subject_tenant_id = @tenant and service_code = @code";
        command.Parameters.AddWithValue("@tenant", tenantId);
        command.Parameters.AddWithValue("@code", code);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    /// <summary>The container's environment: Production, with nothing a test would add.</summary>
    private sealed class ProductionEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Production;

        public string ApplicationName { get; set; } = "Bdaey.Api";

        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
