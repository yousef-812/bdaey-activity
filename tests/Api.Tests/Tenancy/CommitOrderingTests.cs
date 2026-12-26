using System.Net;
using System.Net.Http.Json;
using Bdaey.Api.Tests.Identity;
using Bdaey.Api.Tenancy;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace Bdaey.Api.Tests.Tenancy;

/// <summary>
/// The response ordering contract: the request's transaction commits before the
/// client sees anything, so a 2xx can never describe work that was rolled back,
/// and a failed commit surfaces as a 503 with no internal detail.
///
/// The failure is forced with a deferred constraint trigger on tenant_settings:
/// the INSERT succeeds inside the request's transaction and the trigger raises
/// when that transaction commits — exactly the window the middleware protects.
///
/// These endpoints need a session now, so each test logs in first and sends the
/// CSRF token the login returned.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class CommitOrderingTests : IClassFixture<TenancyApiFactory>
{
    private readonly TenancyApiFactory _factory;
    private readonly TenancyFixture _fixture;

    public CommitOrderingTests(TenancyFixture fixture, TenancyApiFactory factory)
    {
        _fixture = fixture;
        _factory = factory;
    }

    [Fact]
    public async Task Successful_Post_Returns_Created_And_Persists_The_Row()
    {
        const string key = "commit_ordering_ok";
        try
        {
            var client = await SignedInClientAsync();

            var response = await client.PostJsonAsync(
                "/api/tenancy/settings", new { key, value = new[] { "EGP" } });

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);

            // Committed, so a later connection in the same tenant really sees it.
            Assert.Equal(1, await CountSettingAsync(TenancyFixture.TenantA, key));
        }
        finally
        {
            await DeleteSettingAsync(TenancyFixture.TenantA, key);
        }
    }

    [Fact]
    public async Task Failed_Commit_Never_Returns_2xx_And_Stores_Nothing()
    {
        const string key = "commit_ordering_failure";

        await InstallDeferredFailureTriggerAsync();
        try
        {
            var client = await SignedInClientAsync();

            var response = await client.PostJsonAsync(
                "/api/tenancy/settings", new { key, value = new[] { "EGP" } });

            Assert.False(
                response.IsSuccessStatusCode,
                $"Uncommitted work must never come back as success; got {(int)response.StatusCode}.");

            // The commit failed, so the buffered 201 is thrown away.
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);

            // No internal detail: the trigger message stays in the server log.
            Assert.Equal(string.Empty, await response.Content.ReadAsStringAsync());
        }
        finally
        {
            await DropDeferredFailureTriggerAsync();
        }

        // The row went down with the transaction that could not commit.
        Assert.Equal(0, await CountSettingAsync(TenancyFixture.TenantA, key));
    }

    [Fact]
    public async Task Duplicate_Settings_Key_Returns_Empty_Conflict_And_Preserves_Original()
    {
        const string key = "commit_ordering_duplicate";
        try
        {
            var client = await SignedInClientAsync();
            using var created = await client.PostJsonAsync(
                "/api/tenancy/settings", new { key, value = "original" });
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);

            using var duplicate = await client.PostJsonAsync(
                "/api/tenancy/settings", new { key, value = "replacement" });
            Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
            Assert.Empty(await duplicate.Content.ReadAsByteArrayAsync());

            using var read = await client.GetAsync("/api/tenancy/settings");
            Assert.Equal(HttpStatusCode.OK, read.StatusCode);
            var settings = await read.Content.ReadFromJsonAsync<SettingProbe[]>();
            Assert.NotNull(settings);
            Assert.Equal("original", Assert.Single(settings, setting => setting.Key == key).Value.GetString());
        }
        finally
        {
            await DeleteSettingAsync(TenancyFixture.TenantA, key);
        }
    }

    [Fact]
    public async Task Npgsql_Commit_Of_A_Failed_Transaction_Returns_But_Rolls_Back()
    {
        const string key = "driver_silent_rollback";
        await using var conn = new NpgsqlConnection(_fixture.AppConnectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await SetTenantContextAsync(conn, tx, TenancyFixture.TenantA);

        try
        {
            await InsertProbeThenCatchSqlErrorAsync(conn, tx, TenancyFixture.TenantA, key);

            // PostgreSQL completes COMMIT with a ROLLBACK tag. Npgsql 10's
            // CommitAsync can return normally even though no data was stored.
            await tx.CommitAsync();
            Assert.Equal(0, await CountSettingAsync(TenancyFixture.TenantA, key));
        }
        finally
        {
            await conn.CloseAsync();
            await DeleteSettingAsync(TenancyFixture.TenantA, key);
        }
    }

    [Fact]
    public async Task Caught_Sql_Error_Cannot_Release_A_Buffered_201()
    {
        const string key = "middleware_aborted_transaction";
        var endpointReached = false;
        using var factory = _factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.AddSingleton<IStartupFilter>(new AbortProbeStartupFilter(async context =>
            {
                var tenant = context.RequestServices.GetRequiredService<ITenantContext>();
                var db = context.RequestServices.GetRequiredService<AppDbContext>();
                await InsertProbeThenCatchSqlErrorAsync(
                    (NpgsqlConnection)db.Database.GetDbConnection(),
                    (NpgsqlTransaction)db.Database.CurrentTransaction!.GetDbTransaction(), tenant.TenantId, key);
                endpointReached = true;
                context.Response.StatusCode = StatusCodes.Status201Created;
                await context.Response.WriteAsync("This success body must be discarded.");
            }))));
        using var client = factory.CreateClient();
        client.SetHostHeader(TenancyFixture.HostA);

        try
        {
            using var response = await client.PostAsync("/test/aborted-transaction", null);
            Assert.True(endpointReached);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.Empty(await response.Content.ReadAsByteArrayAsync());
            Assert.Equal(0, await CountSettingAsync(TenancyFixture.TenantA, key));
        }
        finally
        {
            await DeleteSettingAsync(TenancyFixture.TenantA, key);
        }
    }

    /// <summary>
    /// A client for the Acme host with a real session: the settings endpoints are
    /// authenticated now, and the CSRF token comes from the login response.
    /// </summary>
    private async Task<AuthTestClient> SignedInClientAsync()
    {
        var client = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        var login = await client.LoginAsync(TenancyFixture.AcmeOwnerEmail, TenancyFixture.Password);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return client;
    }

    private static async Task InsertProbeThenCatchSqlErrorAsync(
        NpgsqlConnection conn, NpgsqlTransaction tx, Guid tenantId, string key)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            insert into tenant_settings (tenant_id, "key", "value") values (@tid, @key, 'null'::jsonb)
            """;
        cmd.Parameters.AddWithValue("@tid", tenantId);
        cmd.Parameters.AddWithValue("@key", key);
        Assert.Equal(1, await cmd.ExecuteNonQueryAsync());

        await using var failureCmd = conn.CreateCommand();
        failureCmd.Transaction = tx;
        failureCmd.CommandText = "select 1 / 0";
        var failure = await Assert.ThrowsAsync<PostgresException>(() => failureCmd.ExecuteScalarAsync());
        Assert.Equal(PostgresErrorCodes.DivisionByZero, failure.SqlState);
    }

    private sealed record SettingProbe(string Key, System.Text.Json.JsonElement Value);

    private sealed class AbortProbeStartupFilter(RequestDelegate probe) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Map("/test/aborted-transaction", branch =>
            {
                branch.UseMiddleware<TenantMiddleware>();
                branch.Run(probe);
            });
            next(app);
        };
    }

    /// <summary>
    /// A deferred constraint trigger on tenant_settings: the INSERT itself is
    /// accepted and the failure only happens at COMMIT.
    /// </summary>
    private async Task InstallDeferredFailureTriggerAsync()
    {
        await ExecuteAsOwnerAsync(
            """
            create or replace function commit_failure_probe() returns trigger
            language plpgsql as $$
            begin
                raise exception 'forced commit failure for the response ordering test';
            end;
            $$;

            create constraint trigger commit_failure_probe_trigger
                after insert on tenant_settings
                deferrable initially deferred
                for each row
                execute function commit_failure_probe();
            """);
    }

    private async Task DropDeferredFailureTriggerAsync()
    {
        await ExecuteAsOwnerAsync(
            """
            drop trigger if exists commit_failure_probe_trigger on tenant_settings;
            drop function if exists commit_failure_probe();
            """);
    }

    private async Task ExecuteAsOwnerAsync(string sql)
    {
        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync();
    }

    /// <summary>
    /// Counts the stored rows for one key as bdaey_app inside a tenant
    /// transaction — the same path a request takes, so row level security applies.
    /// </summary>
    private async Task<int> CountSettingAsync(Guid tenantId, string key)
    {
        await using var conn = new NpgsqlConnection(_fixture.AppConnectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();

        await SetTenantContextAsync(conn, tx, tenantId);

        await using var count = conn.CreateCommand();
        count.Transaction = tx;
        count.CommandText = "select count(*) from tenant_settings where \"key\" = @key";
        count.Parameters.AddWithValue("@key", key);
        var total = Convert.ToInt32(await count.ExecuteScalarAsync());

        await tx.RollbackAsync();
        return total;
    }

    private async Task DeleteSettingAsync(Guid tenantId, string key)
    {
        await using var conn = new NpgsqlConnection(_fixture.AppConnectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();

        await SetTenantContextAsync(conn, tx, tenantId);

        await using var delete = conn.CreateCommand();
        delete.Transaction = tx;
        delete.CommandText = "delete from tenant_settings where \"key\" = @key";
        delete.Parameters.AddWithValue("@key", key);
        await delete.ExecuteNonQueryAsync();

        await tx.CommitAsync();
    }

    private static async Task SetTenantContextAsync(
        NpgsqlConnection conn, NpgsqlTransaction tx, Guid tenantId)
    {
        await using var setContext = conn.CreateCommand();
        setContext.Transaction = tx;
        setContext.CommandText = "select set_config('app.tenant_id', @tid, true)";
        setContext.Parameters.AddWithValue("@tid", tenantId.ToString());
        await setContext.ExecuteNonQueryAsync();
    }
}
