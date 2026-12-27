using System.Net;
using System.Text.Json;
using Bdaey.Api.Tests.Platform;
using Bdaey.Api.Tests.Tenancy;
using Xunit;

namespace Bdaey.Api.Tests.Identity;

/// <summary>
/// The three findings of the 3.4 review: a reset link works from a browser that is already
/// signed in and from one whose session still has to change its password, a link dies with
/// the password it was issued against, and clearing a lockout leaves an audit row.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class RecoveryReviewTests : IClassFixture<TenancyApiFactory>
{
    private const string ResetPath = "/api/auth/reset";
    private const string PasswordPath = "/api/auth/password";
    private const string UsersPath = "/api/users";
    private const string AuditPath = "/api/audit";

    /// <summary>The password the owner sets when creating the account.</summary>
    private const string InitialPassword = "the password the owner set";

    /// <summary>What the user changes it to, clearing the must-change gate.</summary>
    private const string ChosenPassword = "the password the user chose";

    /// <summary>What a reset link sets.</summary>
    private const string NewPassword = "a brand new password";

    private readonly TenancyFixture _fixture;
    private readonly TenancyApiFactory _factory;

    public RecoveryReviewTests(TenancyFixture fixture, TenancyApiFactory factory)
    {
        _fixture = fixture;
        _factory = factory;
    }

    [Fact]
    public async Task A_Reset_Link_Works_From_A_Browser_That_Is_Signed_In()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        var email = UniqueEmail("live-session-reset");
        var userId = await CreateUserAsync(owner, email);
        await ChangePasswordAsync(email);

        var token = TokenFrom(await CreateResetLinkAsync(TenancyFixture.TenantA, userId));

        // The client is signed in: it holds a session cookie and sends no CSRF token, which
        // is exactly what a browser following the mailed link looks like.
        var signedIn = await LoginAsync(TenancyFixture.HostA, email, ChosenPassword);
        var response = await signedIn.PostJsonAsync(
            ResetPath, new { token, newPassword = NewPassword }, withCsrf: false);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task A_Reset_Link_Works_For_An_Account_That_Must_Change_Its_Password()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        var email = UniqueEmail("must-change-reset");
        var userId = await CreateUserAsync(owner, email);

        var token = TokenFrom(await CreateResetLinkAsync(TenancyFixture.TenantA, userId));

        // Still on the temporary password: the gate stops everything else, not the link.
        var mustChange = await LoginAsync(TenancyFixture.HostA, email, InitialPassword);
        var response = await mustChange.PostJsonAsync(
            ResetPath, new { token, newPassword = NewPassword }, withCsrf: false);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task A_Password_Change_Spends_Every_Outstanding_Link()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        var email = UniqueEmail("change-spends-link");
        var userId = await CreateUserAsync(owner, email);
        await ChangePasswordAsync(email);

        var token = TokenFrom(await CreateResetLinkAsync(TenancyFixture.TenantA, userId));

        // The user changes their own password afterwards. A link mailed before that change
        // is a way in that the person who changed the password did not hand out.
        var client = await LoginAsync(TenancyFixture.HostA, email, ChosenPassword);
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await client.PostJsonAsync(
                PasswordPath,
                new { currentPassword = ChosenPassword, newPassword = "a third password" }))
            .StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, (await UseLinkAsync(token)).StatusCode);
    }

    [Fact]
    public async Task An_Admin_Reset_Spends_Every_Outstanding_Link()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        var email = UniqueEmail("admin-reset-spends-link");
        var userId = await CreateUserAsync(owner, email);
        await ChangePasswordAsync(email);

        var token = TokenFrom(await CreateResetLinkAsync(TenancyFixture.TenantA, userId));

        Assert.Equal(
            HttpStatusCode.OK,
            (await owner.PostJsonAsync($"{UsersPath}/{userId}/password")).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, (await UseLinkAsync(token)).StatusCode);
    }

    [Fact]
    public async Task A_Deactivation_Spends_Every_Outstanding_Link()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        var email = UniqueEmail("deactivation-spends-link");
        var userId = await CreateUserAsync(owner, email);
        await ChangePasswordAsync(email);

        var token = TokenFrom(await CreateResetLinkAsync(TenancyFixture.TenantA, userId));

        Assert.Equal(
            HttpStatusCode.OK,
            (await owner.PatchJsonAsync($"{UsersPath}/{userId}", new { isActive = false })).StatusCode);

        // Reactivation must not hand back a link that was mailed before the account was
        // switched off.
        Assert.Equal(
            HttpStatusCode.OK,
            (await owner.PatchJsonAsync($"{UsersPath}/{userId}", new { isActive = true })).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, (await UseLinkAsync(token)).StatusCode);
    }

    [Fact]
    public async Task Clearing_A_Lockout_Is_Audited()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        var email = UniqueEmail("unlock-audit");
        var userId = await CreateUserAsync(owner, email);
        await LockAsync(TenancyFixture.TenantA, userId);

        Assert.Equal(
            HttpStatusCode.NoContent,
            (await owner.PostJsonAsync($"{UsersPath}/{userId}/unlock")).StatusCode);

        var rows = await ReadArrayAsync(await owner.GetAsync($"{AuditPath}?limit=200"));
        Assert.Contains(
            rows,
            row => row.GetProperty("action").GetString() == "user.unlocked"
                   && row.GetProperty("targetId").GetString() == userId.ToString());
    }

    private async Task<HttpResponseMessage> UseLinkAsync(string token)
    {
        var anonymous = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        return await anonymous.PostJsonAsync(
            ResetPath, new { token, newPassword = NewPassword }, withCsrf: false);
    }

    private async Task<AuthTestClient> LoginAsync(string host, string email, string? password = null)
    {
        var client = AuthTestClient.Create(_factory, host);
        var response = await client.LoginAsync(email, password ?? TenancyFixture.Password);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return client;
    }

    private async Task<string> CreateResetLinkAsync(Guid tenantId, Guid userId)
    {
        var admin = await PlatformAdminSeeder.SignedInAsync(_fixture, _factory, "recovery-review-admin");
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
                PasswordPath,
                new { currentPassword = InitialPassword, newPassword = ChosenPassword }))
            .StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await client.PostJsonAsync("/api/auth/logout")).StatusCode);
    }

    private async Task LockAsync(Guid tenantId, Guid userId)
    {
        await using var connection = new Npgsql.NpgsqlConnection(_fixture.OwnerConnectionString);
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
            command.CommandText =
                "update users set failed_login_count = 5, locked_until = now() + interval '10 minutes' " +
                "where tenant_id = @tenantId and id = @id";
            command.Parameters.AddWithValue("@tenantId", tenantId);
            command.Parameters.AddWithValue("@id", userId);
            await command.ExecuteNonQueryAsync();
        }

        await transaction.CommitAsync();
    }

    private static async Task<List<JsonElement>> ReadArrayAsync(HttpResponseMessage response)
    {
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.EnumerateArray().Select(element => element.Clone()).ToList();
    }

    private static string UniqueEmail(string prefix) => $"{prefix}-{Guid.NewGuid():N}@acme.test";
}
