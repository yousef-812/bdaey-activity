using System.Net;
using Bdaey.Api.Tests.Tenancy;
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
        }
        finally
        {
            await ExecAsync("drop trigger if exists sessions_touch_fails on sessions");
            await ExecAsync("drop function if exists fail_session_touch()");
        }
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
