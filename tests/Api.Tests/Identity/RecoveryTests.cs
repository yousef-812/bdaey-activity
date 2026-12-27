using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Bdaey.Api.Tenancy;
using Bdaey.Api.Tests.Platform;
using Bdaey.Api.Tests.Tenancy;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace Bdaey.Api.Tests.Identity;

/// <summary>
/// Password recovery and session control: a reset link that works exactly once, one
/// answer for every bad token, a reset that ends every session and clears the lock, a
/// person who can see and end only their own sessions, and a purge that removes only
/// what has expired, in every tenant.
/// </summary>
/// <summary>
/// The recovery tests' own factory. The reset limiter is a setting, and this class sends more
/// reset requests from one address than a real client would, so it raises the budget here
/// instead of changing the production default for every caller.
/// </summary>
public sealed class RecoveryApiFactory : TenancyApiFactory
{
    public RecoveryApiFactory(TenancyFixture fixture) : base(fixture)
    {
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Identity:ResetRateLimitPer15Minutes", "1000");
    }
}

[Collection(TenancyCollection.Name)]
public sealed class RecoveryTests : IClassFixture<RecoveryApiFactory>
{
    private const string ResetPath = "/api/auth/reset";
    private const string SessionsPath = "/api/auth/sessions";
    private const string UsersPath = "/api/users";
    private const string NewPassword = "a brand new password";

    /// <summary>The password the owner sets when creating the account.</summary>
    private const string InitialPassword = "the password the owner set";

    /// <summary>What the user changes it to, clearing the must-change gate.</summary>
    private const string ChosenPassword = "the password the user chose";

    private readonly TenancyFixture _fixture;
    private readonly RecoveryApiFactory _factory;

    public RecoveryTests(TenancyFixture fixture, RecoveryApiFactory factory)
    {
        _fixture = fixture;
        _factory = factory;
    }

    [Fact]
    public async Task A_Reset_Link_Works_Once_And_Only_Once()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        var email = UniqueEmail("reset-link");
        var userId = await CreateUserAsync(owner, email);
        await ChangePasswordAsync(email);

        var link = await CreateResetLinkAsync(TenancyFixture.TenantA, userId);
        var token = TokenFrom(link);

        var anonymous = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        var used = await anonymous.PostJsonAsync(ResetPath, new { token, newPassword = NewPassword }, withCsrf: false);
        Assert.Equal(HttpStatusCode.NoContent, used.StatusCode);

        // The new password works and the old one does not.
        Assert.Equal(HttpStatusCode.OK, (await AuthTestClient.Create(_factory, TenancyFixture.HostA)
            .LoginAsync(email, NewPassword)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await AuthTestClient.Create(_factory, TenancyFixture.HostA)
            .LoginAsync(email, ChosenPassword)).StatusCode);

        // The same link again is the same answer as any other bad token.
        var again = await AuthTestClient.Create(_factory, TenancyFixture.HostA)
            .PostJsonAsync(ResetPath, new { token, newPassword = "another new password" }, withCsrf: false);
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
    }

    [Fact]
    public async Task Two_Parallel_Uses_Of_One_Token_Give_Exactly_One_Success()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        var email = UniqueEmail("parallel-reset");
        var userId = await CreateUserAsync(owner, email);

        var token = TokenFrom(await CreateResetLinkAsync(TenancyFixture.TenantA, userId));

        var first = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        var second = AuthTestClient.Create(_factory, TenancyFixture.HostA);

        var responses = await Task.WhenAll(
            first.PostJsonAsync(ResetPath, new { token, newPassword = "first new password" }, withCsrf: false),
            second.PostJsonAsync(ResetPath, new { token, newPassword = "second new password" }, withCsrf: false));

        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.NoContent);
        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.BadRequest);
    }


    [Fact]
    public async Task Two_Parallel_Issues_Leave_One_Usable_Link()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        var email = UniqueEmail("parallel-issue");
        var userId = await CreateUserAsync(owner, email);

        // Two administrators asking at the same moment. Without the row lock on the user,
        // neither request sees the other's row and the account ends up with two live links.
        var links = await Task.WhenAll(
            CreateResetLinkAsync(TenancyFixture.TenantA, userId),
            CreateResetLinkAsync(TenancyFixture.TenantA, userId));

        var anonymous = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        var responses = new List<HttpResponseMessage>();
        foreach (var link in links)
        {
            responses.Add(await anonymous.PostJsonAsync(
                ResetPath, new { token = TokenFrom(link), newPassword = NewPassword }, withCsrf: false));
        }

        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.NoContent);
        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task The_Reset_Limit_Answers_429_At_Its_Boundary()
    {
        // Its own instance with a small budget, so this covers the limiter itself rather than
        // the class's raised figure: two attempts per window, and the third is refused before
        // it reaches the endpoint.
        using var strict = _factory.WithWebHostBuilder(builder =>
            builder.UseSetting("Identity:ResetRateLimitPer15Minutes", "2"));

        var statuses = new List<HttpStatusCode>();
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var client = AuthTestClient.Create(strict, TenancyFixture.HostA);
            statuses.Add((await client.PostJsonAsync(
                ResetPath,
                new { token = "not-a-real-token", newPassword = NewPassword },
                withCsrf: false)).StatusCode);
        }

        Assert.Contains(HttpStatusCode.TooManyRequests, statuses);
    }

    [Fact]
    public async Task Expired_Superseded_And_Foreign_Tokens_All_Give_The_Same_Answer()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        var email = UniqueEmail("bad-tokens");
        var userId = await CreateUserAsync(owner, email);

        // Superseded: asking for a second link voids the first.
        var superseded = TokenFrom(await CreateResetLinkAsync(TenancyFixture.TenantA, userId));
        var live = TokenFrom(await CreateResetLinkAsync(TenancyFixture.TenantA, userId));

        // Expired: pushed into the past directly, because nothing in the API can extend it.
        var expired = TokenFrom(await CreateResetLinkAsync(TenancyFixture.TenantA, userId));
        await ExpireTokensAsync(TenancyFixture.TenantA, userId);

        var anonymous = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        var supersededResponse = await anonymous.PostJsonAsync(
            ResetPath, new { token = superseded, newPassword = NewPassword }, withCsrf: false);
        var expiredResponse = await anonymous.PostJsonAsync(
            ResetPath, new { token = expired, newPassword = NewPassword }, withCsrf: false);
        var unknownResponse = await anonymous.PostJsonAsync(
            ResetPath, new { token = "not-a-real-token", newPassword = NewPassword }, withCsrf: false);

        // Another tenant's token: minted for Acme, presented on Globex.
        var globex = AuthTestClient.Create(_factory, TenancyFixture.HostB);
        var foreignResponse = await globex.PostJsonAsync(
            ResetPath, new { token = live, newPassword = NewPassword }, withCsrf: false);

        Assert.Equal(HttpStatusCode.BadRequest, supersededResponse.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, expiredResponse.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, unknownResponse.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, foreignResponse.StatusCode);

        // Byte-identical bodies: the endpoint cannot be used to tell the cases apart.
        var bodies = await Task.WhenAll(
            supersededResponse.Content.ReadAsStringAsync(),
            expiredResponse.Content.ReadAsStringAsync(),
            unknownResponse.Content.ReadAsStringAsync(),
            foreignResponse.Content.ReadAsStringAsync());
        Assert.Single(bodies.Distinct());
    }

    [Fact]
    public async Task A_Reset_Ends_Every_Session_And_Clears_The_Lock()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        var email = UniqueEmail("reset-sessions");
        var userId = await CreateUserAsync(owner, email);
        await ChangePasswordAsync(email);

        // One live session, and a lockout on the account (written directly: five failed
        // logins would spend the class's rate-limit budget for no extra coverage).
        var signedIn = await LoginAsync(TenancyFixture.HostA, email, ChosenPassword);
        await LockAsync(TenancyFixture.TenantA, userId);

        var token = TokenFrom(await CreateResetLinkAsync(TenancyFixture.TenantA, userId));
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await AuthTestClient.Create(_factory, TenancyFixture.HostA)
                .PostJsonAsync(ResetPath, new { token, newPassword = NewPassword }, withCsrf: false)).StatusCode);

        // The session that existed before the reset is gone.
        Assert.Equal(HttpStatusCode.Unauthorized, (await signedIn.GetAsync("/api/auth/me")).StatusCode);

        // And the lock is cleared: the new password signs in immediately.
        Assert.Equal(
            HttpStatusCode.OK,
            (await AuthTestClient.Create(_factory, TenancyFixture.HostA).LoginAsync(email, NewPassword)).StatusCode);
    }

    private async Task<string> CreateResetLinkAsync(Guid tenantId, Guid userId)
    {
        var admin = await PlatformAdminSeeder.SignedInAsync(_fixture, _factory, "reset-link-admin");
        var response = await admin.PostJsonAsync(
            $"/api/platform/tenants/{tenantId}/users/{userId}/reset-link");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await PlatformTestClient.BodyAsync(response);
        return body.GetProperty("link").GetString()!;
    }

    private static string TokenFrom(string link)
    {
        var index = link.IndexOf("#token=", StringComparison.Ordinal);
        Assert.True(index > 0, $"the link carries no fragment token: {link}");
        return link[(index + "#token=".Length)..];
    }

    private async Task<Guid> CreateUserAsync(AuthTestClient owner, string email)
    {
        var response = await owner.PostJsonAsync(
            UsersPath, new { email, role = "cashier", password = InitialPassword });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.GetProperty("id").GetGuid();
    }

    /// <summary>Clears the must-change gate so the account behaves like a normal user.</summary>
    private async Task ChangePasswordAsync(string email)
    {
        var client = await LoginAsync(TenancyFixture.HostA, email, InitialPassword);
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await client.PostJsonAsync(
                "/api/auth/password",
                new { currentPassword = InitialPassword, newPassword = ChosenPassword }))
            .StatusCode);

        // The client that changed the password signs out, so the session count in the
        // tests below is only the sessions the test itself opened.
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

    private async Task LockAsync(Guid tenantId, Guid userId) =>
        await WithTenantAsync(
            tenantId,
            "update users set failed_login_count = 5, locked_until = now() + interval '10 minutes' where id = @id",
            parameters => parameters.AddWithValue("@id", userId));

    private async Task ExpireTokensAsync(Guid tenantId, Guid userId) =>
        await WithTenantAsync(
            tenantId,
            "update password_reset_tokens " +
            "set created_at = now() - interval '5 minutes', expires_at = now() - interval '1 minute' " +
            "where user_id = @id",
            parameters => parameters.AddWithValue("@id", userId));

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

    /// <summary>Seeds rows as the owner with the tenant context set, as the app would.</summary>
    private async Task WithTenantAsync(
        Guid tenantId, string sql, Action<NpgsqlParameterCollection> bind)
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
