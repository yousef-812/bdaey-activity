using System.Net;
using Bdaey.Api.Tenancy;
using Bdaey.Api.Tests.Identity;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace Bdaey.Api.Tests.Tenancy;

/// <summary>
/// The read path: a safe method resolves the tenant and then holds nothing. Each read
/// runs in its own short READ ONLY transaction, committed before the response is
/// written, so a slow read occupies neither a transaction nor a pooled connection while
/// it runs, and a write on that path is refused by the database.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class ReadPathTests : IClassFixture<TenancyApiFactory>
{
    private static TaskCompletionSource<int> _readFinished =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private readonly TenancyApiFactory _factory;
    private readonly TenancyFixture _fixture;

    public ReadPathTests(TenancyFixture fixture, TenancyApiFactory factory)
    {
        _fixture = fixture;
        _factory = factory;
    }

    [Fact]
    public async Task A_Slow_Read_Holds_No_Transaction_And_No_Connection_While_It_Runs()
    {
        _readFinished = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);

        using var factory = ProbeFactory();
        using var client = CreateClient(factory);

        var request = new HttpRequestMessage(HttpMethod.Get, "/test/slow-read");
        request.Headers.Host = TenancyFixture.HostA;

        var pending = client.SendAsync(request);

        // The request is now inside its deliberate pause, after its read committed.
        var settingsRead = await _readFinished.Task.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(1, settingsRead);

        // Nothing is held while it waits: no open transaction and no busy connection.
        Assert.Equal(0, await CountBusyAppConnectionsAsync());

        var response = await pending;
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("settings=1", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_Write_On_The_Read_Path_Is_Refused_By_The_Read_Only_Transaction()
    {
        using var factory = ProbeFactory();
        using var client = CreateClient(factory);

        var request = new HttpRequestMessage(HttpMethod.Get, "/test/read-only-write");
        request.Headers.Host = TenancyFixture.HostA;

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        // 25006 = read_only_sql_transaction.
        Assert.Equal("25006", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Two_Tenants_Reading_In_Parallel_Through_A_One_Connection_Pool_Stay_Separate()
    {
        // A pool of one: every read has to finish and give the connection back before
        // the other request can have it, so nothing may be held for a request's length.
        using var factory = _factory.WithWebHostBuilder(builder => builder.UseSetting(
            "ConnectionStrings:App", _fixture.AppConnectionString + ";Maximum Pool Size=1"));

        var acme = AuthTestClient.Create(factory, TenancyFixture.HostA);
        var globex = AuthTestClient.Create(factory, TenancyFixture.HostB);

        Assert.Equal(
            HttpStatusCode.OK,
            (await acme.LoginAsync(TenancyFixture.AcmeOwnerEmail, TenancyFixture.Password)).StatusCode);
        Assert.Equal(
            HttpStatusCode.OK,
            (await globex.LoginAsync(TenancyFixture.GlobexOwnerEmail, TenancyFixture.Password)).StatusCode);

        var responses = await Task.WhenAll(
            acme.GetAsync("/api/tenancy/settings"),
            globex.GetAsync("/api/tenancy/settings"));

        Assert.Equal(HttpStatusCode.OK, responses[0].StatusCode);
        Assert.Equal(HttpStatusCode.OK, responses[1].StatusCode);

        var acmeBody = await responses[0].Content.ReadAsStringAsync();
        var globexBody = await responses[1].Content.ReadAsStringAsync();

        Assert.Contains("EGP", acmeBody, StringComparison.Ordinal);
        Assert.DoesNotContain("USD", acmeBody, StringComparison.Ordinal);
        Assert.Contains("USD", globexBody, StringComparison.Ordinal);
        Assert.DoesNotContain("EGP", globexBody, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_Authenticated_Write_Succeeds_Through_A_One_Connection_Pool()
    {
        // The write path holds the pool's only connection for the whole request, and
        // authentication used to ask for a second one from inside it. With a pool of one
        // that is a deadlock: the request waits for a connection only it can release.
        using var factory = _factory.WithWebHostBuilder(builder => builder.UseSetting(
            "ConnectionStrings:App", _fixture.AppConnectionString + ";Maximum Pool Size=1"));

        var client = AuthTestClient.Create(factory, TenancyFixture.HostA);
        Assert.Equal(
            HttpStatusCode.OK,
            (await client.LoginAsync(TenancyFixture.AcmeOwnerEmail, TenancyFixture.Password)).StatusCode);

        const string key = "pool_pressure_write";
        try
        {
            var created = await client.PostJsonAsync("/api/tenancy/settings", new { key, value = "one" });
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);

            // And the write really landed, read back through the same single connection.
            var read = await client.GetAsync("/api/tenancy/settings?limit=200");
            Assert.Equal(HttpStatusCode.OK, read.StatusCode);
            Assert.Contains(key, await read.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }
        finally
        {
            await TenantDatabase.ExecuteAsync(
                _fixture,
                TenancyFixture.TenantA,
                "delete from tenant_settings where key = @key",
                parameters => parameters.AddWithValue("@key", key));
        }
    }

    private WebApplicationFactory<Program> ProbeFactory() =>
        _factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.AddSingleton<IStartupFilter>(new ReadProbeStartupFilter())));

    private static HttpClient CreateClient(WebApplicationFactory<Program> factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = false,
        });

    /// <summary>
    /// Busy means: an open transaction or a query running, as bdaey_app. An idle pooled
    /// connection is not busy, and an idle connection is exactly what a read should
    /// leave behind.
    /// </summary>
    private async Task<int> CountBusyAppConnectionsAsync()
    {
        await using var connection = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            select count(*)
            from pg_stat_activity
            where datname = current_database()
              and usename = 'bdaey_app'
              and (xact_start is not null or state = 'active')
            """;
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    /// <summary>Two probe endpoints, mapped before the app's own pipeline.</summary>
    private sealed class ReadProbeStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Map("/test/slow-read", branch =>
            {
                branch.UseMiddleware<TenantMiddleware>();
                branch.Run(SlowReadAsync);
            });

            app.Map("/test/read-only-write", branch =>
            {
                branch.UseMiddleware<TenantMiddleware>();
                branch.Run(ReadOnlyWriteAsync);
            });

            next(app);
        };

        private static async Task SlowReadAsync(HttpContext context)
        {
            var db = context.RequestServices.GetRequiredService<TenantDb>();

            var settings = await db.InTenantAsync(
                async (connection, transaction, ct) =>
                {
                    await using var command = connection.CreateCommand();
                    command.Transaction = transaction;
                    command.CommandText = "select count(*) from tenant_settings";
                    return Convert.ToInt32(await command.ExecuteScalarAsync(ct));
                },
                context.RequestAborted);

            _readFinished.TrySetResult(settings);

            // The request stays open. The read transaction is already committed and its
            // connection is back in the pool: that is the property under test.
            await Task.Delay(TimeSpan.FromSeconds(2), context.RequestAborted);

            context.Response.StatusCode = StatusCodes.Status200OK;
            await context.Response.WriteAsync($"settings={settings}");
        }

        private static async Task ReadOnlyWriteAsync(HttpContext context)
        {
            var db = context.RequestServices.GetRequiredService<TenantDb>();
            string outcome;

            try
            {
                await db.InTenantAsync(
                    async (connection, transaction, ct) =>
                    {
                        await using var command = connection.CreateCommand();
                        command.Transaction = transaction;
                        command.CommandText = """
                            insert into tenant_settings (tenant_id, "key", "value")
                            values (nullif(current_setting('app.tenant_id', true), '')::uuid,
                                    'read_path_write_probe', '"x"'::jsonb)
                            """;
                        await command.ExecuteNonQueryAsync(ct);
                        return 0;
                    },
                    context.RequestAborted);

                outcome = "accepted";
            }
            catch (PostgresException exception)
            {
                outcome = exception.SqlState;
            }

            context.Response.StatusCode = StatusCodes.Status200OK;
            await context.Response.WriteAsync(outcome);
        }
    }
}
