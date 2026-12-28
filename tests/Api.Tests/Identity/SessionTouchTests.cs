using System.Net;
using Bdaey.Api.Tests.Tenancy;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Xunit;

namespace Bdaey.Api.Tests.Identity;

/// <summary>
/// The session touch is bookkeeping. A request whose touch fails must still do its own work:
/// the touch ran inside the request's transaction, so one failure there left that transaction
/// aborted and the business write behind it answered 500.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class SessionTouchTests : IClassFixture<TenancyApiFactory>
{
    private readonly TenancyApiFactory _factory;
    private readonly TenancyFixture _fixture;

    public SessionTouchTests(TenancyApiFactory factory, TenancyFixture fixture)
    {
        _factory = factory;
        _fixture = fixture;
    }

    [Fact]
    public async Task A_Failing_Touch_Does_Not_Take_The_Request_Down()
    {
        var owner = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        Assert.Equal(
            HttpStatusCode.OK,
            (await owner.LoginAsync(TenancyFixture.AcmeOwnerEmail, TenancyFixture.Password)).StatusCode);

        // Make the next touch due, before the trigger exists to block the update that ages it.
        await ExecAsync("update sessions set last_seen_at = now() - interval '1 hour'");
        await ExecAsync("""
            create or replace function fail_session_touch() returns trigger as $$
            begin raise exception 'touch refused'; end; $$ language plpgsql;
            create trigger sessions_touch_fails before update on sessions
              for each row execute function fail_session_touch();
            """);

        try
        {
            var name = "Touch " + Guid.NewGuid().ToString("N")[..8];
            var created = await owner.PostJsonAsync("/api/branches", new { name, isOnline = false });
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);

            // Not just a 201: the write is in the database.
            var page = await owner.GetAsync("/api/branches");
            Assert.Equal(HttpStatusCode.OK, page.StatusCode);
            Assert.Contains(name, await page.Content.ReadAsStringAsync());

            // And the transaction the touch rolled back inside was left usable: the next
            // write on the same session works too, so the savepoint did not poison anything.
            var second = "After " + Guid.NewGuid().ToString("N")[..8];
            var again = await owner.PostJsonAsync("/api/branches", new { name = second, isOnline = false });
            Assert.Equal(HttpStatusCode.Created, again.StatusCode);
        }
        finally
        {
            await ExecAsync("drop trigger if exists sessions_touch_fails on sessions");
            await ExecAsync("drop function if exists fail_session_touch()");
        }
    }

    [Fact]
    public async Task A_Touch_Works_When_The_Application_Pool_Has_One_Connection()
    {
        // One connection for the whole application. If the touch took a second one while a
        // request held the first, this request would wait for it until the pool timed out.
        // The touch runs during authentication, before the endpoint opens the request's
        // connection, so it has to take the one connection in turn and give it back.
        using var factory = new OneConnectionFactory(_fixture);
        var owner = AuthTestClient.Create(factory, TenancyFixture.HostA);
        Assert.Equal(
            HttpStatusCode.OK,
            (await owner.LoginAsync(TenancyFixture.AcmeOwnerEmail, TenancyFixture.Password)).StatusCode);

        await ExecAsync("update sessions set last_seen_at = now() - interval '1 hour'");
        var before = await NewestSeenAsync();

        var name = "Pool " + Guid.NewGuid().ToString("N")[..8];
        var created = await owner.PostJsonAsync("/api/branches", new { name, isOnline = false });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        // And the touch really ran: the session that made the request moved its timestamp.
        var after = await NewestSeenAsync();
        Assert.True(after > before, $"the touch did not move last_seen_at: before={before:O} after={after:O}");
    }

    /// <summary>The same host, with the application's connection pool held to one connection.</summary>
    private sealed class OneConnectionFactory : WebApplicationFactory<Program>
    {
        private readonly TenancyFixture _fixture;

        public OneConnectionFactory(TenancyFixture fixture) => _fixture = fixture;

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(Environments.Development);
            builder.UseSetting("BDAEY_CSRF_KEY", "test-csrf-key-with-at-least-32-bytes-of-material");
            builder.UseSetting("BDAEY_SEED_DEV", "0");
            builder.UseSetting(
                "ConnectionStrings:App",
                new NpgsqlConnectionStringBuilder(_fixture.AppConnectionString) { MaxPoolSize = 1 }.ConnectionString);
            builder.UseSetting("ConnectionStrings:Migrations", _fixture.OwnerConnectionString);
            builder.UseSetting("ConnectionStrings:Platform", _fixture.PlatformConnectionString);
            builder.UseSetting("BDAEY_PLATFORM_HOST", "admin.localhost");
            builder.UseSetting("BDAEY_SECRETS_KEY", "test-secrets-key-with-at-least-32-bytes-of-material");
            builder.UseSetting("Platform:TotpRateLimitPer5Minutes", "1000");
            builder.UseSetting("Storefront:OrderRateLimitPer10Minutes", "1000");
        }
    }

    /// <summary>
    /// The newest last_seen_at among this shop's sessions. The owner's connection is under
    /// FORCE row level security too, so the tenant has to be set before anything is visible:
    /// without it this reads nothing and reports success for a touch that never happened.
    /// </summary>
    private async Task<DateTime> NewestSeenAsync()
    {
        await using var connection = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        await using (var context = connection.CreateCommand())
        {
            context.Transaction = transaction;
            context.CommandText = "select set_config('app.tenant_id', @tenantId, true)";
            context.Parameters.AddWithValue("@tenantId", TenancyFixture.TenantA.ToString());
            await context.ExecuteNonQueryAsync();
        }

        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "select max(last_seen_at) from sessions";
        var seen = await command.ExecuteScalarAsync();
        await transaction.CommitAsync();
        return seen is DateTime value ? value : DateTime.MinValue;
    }
    /// <summary>Runs one statement as the schema owner with this shop's context set.</summary>
    private async Task ExecAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        await using (var context = connection.CreateCommand())
        {
            context.Transaction = transaction;
            context.CommandText = "select set_config('app.tenant_id', @tenantId, true)";
            context.Parameters.AddWithValue("@tenantId", TenancyFixture.TenantA.ToString());
            await context.ExecuteNonQueryAsync();
        }

        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = sql;
            await command.ExecuteNonQueryAsync();
        }

        await transaction.CommitAsync();
    }
}
