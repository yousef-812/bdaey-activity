using System.Net;
using System.Text.Json;
using Bdaey.Api.Tenancy;
using Bdaey.Api.Tests.Tenancy;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace Bdaey.Api.Tests.Identity;

/// <summary>
/// Session control and the daily purge: a person sees and ends only their own sessions,
/// an owner can clear a lockout, and the purge removes expired rows in every tenant and
/// nothing else.
///
/// A separate class from the reset tests on purpose: the login rate limiter is per
/// application instance, so each class gets its own budget instead of competing for one.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class SessionControlTests : IClassFixture<TenancyApiFactory>
{
    private const string SessionsPath = "/api/auth/sessions";
    private const string UsersPath = "/api/users";
    private const string InitialPassword = "the password the owner set";
    private const string ChosenPassword = "the password the user chose";

    private readonly TenancyFixture _fixture;
    private readonly TenancyApiFactory _factory;

    public SessionControlTests(TenancyFixture fixture, TenancyApiFactory factory)
    {
        _fixture = fixture;
        _factory = factory;
    }

    [Fact]
    public async Task A_User_Sees_And_Ends_Only_Their_Own_Sessions()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        var email = UniqueEmail("sessions");
        var userId = await CreateUserAsync(owner, email);
        await ChangePasswordAsync(email);

        var first = await LoginAsync(TenancyFixture.HostA, email, ChosenPassword);
        var second = await LoginAsync(TenancyFixture.HostA, email, ChosenPassword);

        var list = await first.GetAsync(SessionsPath);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var sessions = (await ReadArrayAsync(list));
        Assert.Equal(2, sessions.Count);
        Assert.Single(sessions, session => session.GetProperty("current").GetBoolean());

        // End the other one by id; it stops working on its next request.
        var other = sessions.Single(session => !session.GetProperty("current").GetBoolean());
        var otherId = other.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await first.DeleteAsync($"{SessionsPath}/{otherId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await second.GetAsync("/api/auth/me")).StatusCode);

        // Another account's session id is a 404, never a 403 that confirms it exists.
        var otherUser = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOrdersEmail);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await otherUser.DeleteAsync($"{SessionsPath}/{Guid.NewGuid()}")).StatusCode);

        // "End all the others" leaves the caller signed in.
        var third = await LoginAsync(TenancyFixture.HostA, email, ChosenPassword);
        var revoked = await first.DeleteAsync(SessionsPath);
        Assert.Equal(HttpStatusCode.OK, revoked.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await third.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await first.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task An_Owner_Can_Clear_A_Lockout()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        var email = UniqueEmail("unlock");
        var userId = await CreateUserAsync(owner, email);
        await ChangePasswordAsync(email);

        for (var attempt = 0; attempt < 5; attempt++)
        {
            await AuthTestClient.Create(_factory, TenancyFixture.HostA)
                .LoginAsync(email, "the wrong password entirely");
        }

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await AuthTestClient.Create(_factory, TenancyFixture.HostA)
                .LoginAsync(email, ChosenPassword)).StatusCode);

        Assert.Equal(
            HttpStatusCode.NoContent,
            (await owner.PostJsonAsync($"{UsersPath}/{userId}/unlock")).StatusCode);

        Assert.Equal(
            HttpStatusCode.OK,
            (await AuthTestClient.Create(_factory, TenancyFixture.HostA)
                .LoginAsync(email, ChosenPassword)).StatusCode);

        // A user who is not there is a 404, not a silent success.
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await owner.PostJsonAsync($"{UsersPath}/{Guid.NewGuid()}/unlock")).StatusCode);
    }

    [Fact]
    public async Task The_Purge_Removes_Only_Expired_Rows_In_Every_Tenant()
    {
        var purger = _factory.Services.GetRequiredService<ExpiredDataPurger>();

        // One expired session and one live session in each tenant, plus an expired token.
        foreach (var (tenantId, userId) in new[]
                 {
                     (TenancyFixture.TenantA, TenancyFixture.AcmeCashierId),
                     (TenancyFixture.TenantB, TenancyFixture.GlobexOwnerId),
                 })
        {
            await SeedSessionAsync(tenantId, userId, expired: true);
            await SeedSessionAsync(tenantId, userId, expired: false);
            await SeedExpiredTokenAsync(tenantId, userId);
        }

        var removed = await purger.PurgeAsync(CancellationToken.None);
        Assert.True(removed >= 4, $"expected at least four rows purged, removed {removed}");

        foreach (var tenantId in new[] { TenancyFixture.TenantA, TenancyFixture.TenantB })
        {
            Assert.Equal(
                0L,
                await TenantDatabase.ScalarAsync<long>(
                    _fixture,
                    tenantId,
                    "select count(*) from sessions where expires_at <= now()"));
            Assert.Equal(
                0L,
                await TenantDatabase.ScalarAsync<long>(
                    _fixture,
                    tenantId,
                    "select count(*) from password_reset_tokens where expires_at <= now()"));

            // The live session is untouched.
            Assert.True(
                await TenantDatabase.ScalarAsync<long>(
                    _fixture,
                    tenantId,
                    "select count(*) from sessions where expires_at > now()") >= 1);
        }
    }


    private async Task<Guid> CreateUserAsync(AuthTestClient owner, string email)
    {
        var response = await owner.PostJsonAsync(
            UsersPath, new { email, role = "cashier", password = InitialPassword });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.GetProperty("id").GetGuid();
    }

    /// <summary>Clears the must-change gate, and signs that client out again.</summary>
    private async Task ChangePasswordAsync(string email)
    {
        var client = await LoginAsync(TenancyFixture.HostA, email, InitialPassword);
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await client.PostJsonAsync(
                "/api/auth/password",
                new { currentPassword = InitialPassword, newPassword = ChosenPassword })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostJsonAsync("/api/auth/logout")).StatusCode);
    }

    private async Task<AuthTestClient> LoginAsync(string host, string email, string? password = null)
    {
        var client = AuthTestClient.Create(_factory, host);
        var response = await client.LoginAsync(email, password ?? TenancyFixture.Password);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return client;
    }

    private static async Task<List<JsonElement>> ReadArrayAsync(HttpResponseMessage response)
    {
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.EnumerateArray().Select(element => element.Clone()).ToList();
    }

    private async Task SeedSessionAsync(Guid tenantId, Guid userId, bool expired) =>
        await WithTenantAsync(
            tenantId,
            expired
                ? "insert into sessions (tenant_id, token_hash, user_id, created_at, last_seen_at, expires_at) " +
                  "values (@tenantId, sha256(@seed::bytea), @id, now() - interval '2 hours', now() - interval '2 hours', now() - interval '1 hour')"
                : "insert into sessions (tenant_id, token_hash, user_id, created_at, last_seen_at, expires_at) " +
                  "values (@tenantId, sha256(@seed::bytea), @id, now(), now(), now() + interval '1 hour')",
            parameters =>
            {
                parameters.AddWithValue("@tenantId", tenantId);
                parameters.AddWithValue("@id", userId);
                parameters.AddWithValue("@seed", System.Text.Encoding.UTF8.GetBytes(Guid.NewGuid().ToString("N")));
            });

    private async Task SeedExpiredTokenAsync(Guid tenantId, Guid userId) =>
        await WithTenantAsync(
            tenantId,
            "insert into password_reset_tokens (tenant_id, user_id, token_hash, created_at, expires_at) " +
            "values (@tenantId, @id, sha256(@seed::bytea), now() - interval '1 hour', now() - interval '1 minute')",
            parameters =>
            {
                parameters.AddWithValue("@tenantId", tenantId);
                parameters.AddWithValue("@id", userId);
                parameters.AddWithValue("@seed", System.Text.Encoding.UTF8.GetBytes(Guid.NewGuid().ToString("N")));
            });

    private async Task WithTenantAsync(Guid tenantId, string sql, Action<NpgsqlParameterCollection> bind)
    {
        await using var connection = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        await using (var scope = connection.CreateCommand())
        {
            scope.Transaction = transaction;
            scope.CommandText = "select set_config('app.tenant_id', @tenantId, true)";
            scope.Parameters.AddWithValue("@tenantId", tenantId.ToString());
            await scope.ExecuteNonQueryAsync();
        }

        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = sql;
            bind(command.Parameters);
            await command.ExecuteNonQueryAsync();
        }

        await transaction.CommitAsync();
    }

    private static string UniqueEmail(string prefix) => $"{prefix}-{Guid.NewGuid():N}@acme.test";
}
