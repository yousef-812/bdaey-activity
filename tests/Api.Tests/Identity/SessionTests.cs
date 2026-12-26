using System.Net;
using Bdaey.Api.Identity;
using Bdaey.Api.Tests.Tenancy;
using Npgsql;
using Xunit;

namespace Bdaey.Api.Tests.Identity;

/// <summary>
/// The session itself: it belongs to one tenant, it ends on logout, it ends when it
/// expires, it ends the moment its user is deactivated, and the database refuses to
/// point it at another tenant's user.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class SessionTests : IClassFixture<TenancyApiFactory>
{
    private readonly TenancyApiFactory _factory;
    private readonly TenancyFixture _fixture;

    public SessionTests(TenancyFixture fixture, TenancyApiFactory factory)
    {
        _fixture = fixture;
        _factory = factory;
    }

    [Fact]
    public async Task A_Cookie_Minted_For_One_Tenant_Is_401_For_Another()
    {
        var acme = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        Assert.Equal(
            HttpStatusCode.OK,
            (await acme.LoginAsync(TenancyFixture.AcmeOwnerEmail, TenancyFixture.Password)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await acme.GetAsync("/api/auth/me")).StatusCode);

        // The very same cookie, presented to the other tenant's host.
        var asGlobex = await acme.GetAsync("/api/auth/me", host: TenancyFixture.HostB);
        Assert.Equal(HttpStatusCode.Unauthorized, asGlobex.StatusCode);

        // And the other tenant's own user still logs in normally.
        var globex = AuthTestClient.Create(_factory, TenancyFixture.HostB);
        Assert.Equal(
            HttpStatusCode.OK,
            (await globex.LoginAsync(TenancyFixture.GlobexOwnerEmail, TenancyFixture.Password)).StatusCode);
    }

    [Fact]
    public async Task Logout_Ends_The_Session_Immediately()
    {
        var client = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        Assert.Equal(
            HttpStatusCode.OK,
            (await client.LoginAsync(TenancyFixture.AcmeOwnerEmail, TenancyFixture.Password)).StatusCode);

        var sessionToken = client.Cookie![(SessionCookie.Name.Length + 1)..];

        var logout = await client.PostJsonAsync("/api/auth/logout");
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);

        // The cookie is cleared with the attributes it was set with, Path=/ included.
        var setCookie = Assert.Single(logout.Headers.GetValues("Set-Cookie"));
        Assert.StartsWith(SessionCookie.Name + "=", setCookie, StringComparison.Ordinal);
        Assert.Contains("path=/", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("expires=Thu, 01 Jan 1970", setCookie, StringComparison.OrdinalIgnoreCase);

        // The old cookie is worthless straight away: the row is gone, not just hidden.
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);

        var remaining = await TenantDatabase.ScalarAsync<long>(
            _fixture,
            TenancyFixture.TenantA,
            "select count(*) from sessions where token_hash = @hash",
            parameters => parameters.AddWithValue("@hash", SessionToken.Hash(sessionToken)));
        Assert.Equal(0L, remaining);
    }

    [Fact]
    public async Task Re_Login_Revokes_The_Previous_Session_And_Needs_No_Csrf_Token()
    {
        var client = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        Assert.Equal(
            HttpStatusCode.OK,
            (await client.LoginAsync(TenancyFixture.AcmeOwnerEmail, TenancyFixture.Password)).StatusCode);

        var firstCookie = client.Cookie!;
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/auth/me")).StatusCode);

        // Re-login with the old cookie still presented and no X-CSRF-Token: this used
        // to be refused with 403 by the CSRF check.
        var second = await client.LoginAsync(TenancyFixture.AcmeOwnerEmail, TenancyFixture.Password);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);

        var secondCookie = client.Cookie!;
        Assert.NotEqual(firstCookie, secondCookie);

        // The session the old cookie pointed at is revoked on the server, not just
        // replaced in the browser.
        client.UseCookie(firstCookie);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);

        client.UseCookie(secondCookie);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Two_Concurrent_Requests_With_The_Same_Session_Both_Succeed()
    {
        var client = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        Assert.Equal(
            HttpStatusCode.OK,
            (await client.LoginAsync(TenancyFixture.AcmeOwnerEmail, TenancyFixture.Password)).StatusCode);

        // Make last_seen_at stale, so both requests want to refresh it and one would
        // otherwise wait on the row lock the other holds until its request ends.
        await TenantDatabase.ExecuteAsync(
            _fixture,
            TenancyFixture.TenantA,
            "update sessions set last_seen_at = now() - interval '10 minutes' where user_id = @userId",
            parameters => parameters.AddWithValue("@userId", TenancyFixture.AcmeOwnerId));

        var first = client.GetAsync("/api/auth/me");
        var second = client.GetAsync("/api/auth/me");
        var responses = await Task.WhenAll(first, second);

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
    }

    [Fact]
    public async Task An_Expired_Session_Is_401()
    {
        var sessionToken = "expired-session-probe-token";

        await TenantDatabase.WithTransactionAsync(
            _fixture,
            TenancyFixture.TenantA,
            async (connection, transaction) =>
            {
                await using var insert = connection.CreateCommand();
                insert.Transaction = transaction;
                insert.CommandText = """
                    insert into sessions (tenant_id, token_hash, user_id, created_at, last_seen_at, expires_at)
                    values (@tenantId, @tokenHash, @userId,
                            now() - interval '15 days', now() - interval '15 days', now() - interval '1 day')
                    """;
                insert.Parameters.AddWithValue("@tenantId", TenancyFixture.TenantA);
                insert.Parameters.AddWithValue("@tokenHash", SessionToken.Hash(sessionToken));
                insert.Parameters.AddWithValue("@userId", TenancyFixture.AcmeOwnerId);
                await insert.ExecuteNonQueryAsync();
            });

        var client = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        client.UseSessionToken(sessionToken);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Deactivating_A_User_Ends_Their_Session_Immediately()
    {
        var client = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        Assert.Equal(
            HttpStatusCode.OK,
            (await client.LoginAsync(TenancyFixture.AcmeDeactivateEmail, TenancyFixture.Password)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/auth/me")).StatusCode);

        // The product's own deactivation, run inside a tenant transaction the way the
        // admin endpoint will run it.
        await TenantDatabase.WithTransactionAsync(
            _fixture,
            TenancyFixture.TenantA,
            (connection, transaction) => UserAccounts.DeactivateAsync(
                connection, transaction, TenancyFixture.TenantA, TenancyFixture.AcmeDeactivateId));

        // The next request fails, and there is no session row left to present.
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);

        var sessions = await TenantDatabase.ScalarAsync<long>(
            _fixture,
            TenancyFixture.TenantA,
            "select count(*) from sessions where user_id = @userId",
            parameters => parameters.AddWithValue("@userId", TenancyFixture.AcmeDeactivateId));
        Assert.Equal(0L, sessions);

        // And the password no longer logs in either.
        var again = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await again.LoginAsync(TenancyFixture.AcmeDeactivateEmail, TenancyFixture.Password)).StatusCode);
    }

    [Fact]
    public async Task A_Session_Cannot_Point_At_A_User_Of_Another_Tenant()
    {
        // Tenant A's context, a Globex user id: row level security accepts the tenant
        // id and the composite foreign key refuses the user.
        var failure = await Assert.ThrowsAsync<PostgresException>(() =>
            TenantDatabase.WithTransactionAsync(
                _fixture,
                TenancyFixture.TenantA,
                async (connection, transaction) =>
                {
                    await using var insert = connection.CreateCommand();
                    insert.Transaction = transaction;
                    insert.CommandText = """
                        insert into sessions (tenant_id, token_hash, user_id, expires_at)
                        values (@tenantId, @tokenHash, @userId, now() + interval '1 day')
                        """;
                    insert.Parameters.AddWithValue("@tenantId", TenancyFixture.TenantA);
                    insert.Parameters.AddWithValue("@tokenHash", SessionToken.Hash("cross-tenant-probe"));
                    insert.Parameters.AddWithValue("@userId", TenancyFixture.GlobexOwnerId);
                    await insert.ExecuteNonQueryAsync();
                }));

        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, failure.SqlState);
    }
}
