using System.Net;
using System.Text.Json;
using Bdaey.Api.Tests.Tenancy;
using Xunit;

namespace Bdaey.Api.Tests.Identity;

/// <summary>
/// What a role change, an admin reset and a deactivation do to a session that is already
/// open: the role is re-read on every request, a reset or a deactivation ends the
/// sessions the account had, and an account that must change its password can do nothing
/// else until it has.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class UserAdminSessionTests : IClassFixture<TenancyApiFactory>
{
    private const string UsersPath = "/api/users";
    private const string MePath = "/api/auth/me";
    private const string PasswordPath = "/api/auth/password";
    private const string InitialPassword = "the password the owner set";
    private const string ChosenPassword = "the password the user chose";

    private readonly TenancyApiFactory _factory;

    public UserAdminSessionTests(TenancyApiFactory factory) => _factory = factory;

    [Fact]
    public async Task A_Role_Change_Applies_To_The_Very_Next_Request()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        var email = UniqueEmail("promote");
        var userId = await CreateUserAsync(owner, email, "cashier");

        // The new account starts gated: it may read who it is and change its password,
        // and nothing else.
        var user = await LoginAsync(TenancyFixture.HostA, email, InitialPassword);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync(UsersPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await ChangePasswordAsync(user, InitialPassword, ChosenPassword)).StatusCode);

        // The gate lifts on the next request, without a new login: the session re-reads
        // the account every time.
        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync(UsersPath)).StatusCode);

        var promoted = await owner.PatchJsonAsync($"{UsersPath}/{userId}", new { role = "owner" });
        Assert.Equal(HttpStatusCode.OK, promoted.StatusCode);

        // Same cookie, same session: the very next request is allowed.
        Assert.Equal(HttpStatusCode.OK, (await user.GetAsync(UsersPath)).StatusCode);

        // And back down, again on the next request.
        Assert.Equal(HttpStatusCode.OK, (await owner.PatchJsonAsync($"{UsersPath}/{userId}", new { role = "cashier" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync(UsersPath)).StatusCode);
    }

    [Fact]
    public async Task An_Admin_Reset_Hands_Over_A_Temporary_Password_And_Ends_The_Old_Sessions()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        var email = UniqueEmail("reset");
        var userId = await CreateUserAsync(owner, email, "cashier");

        var user = await LoginAsync(TenancyFixture.HostA, email, InitialPassword);
        Assert.Equal(HttpStatusCode.NoContent, (await ChangePasswordAsync(user, InitialPassword, ChosenPassword)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await user.GetAsync(MePath)).StatusCode);

        var reset = await owner.PostJsonAsync($"{UsersPath}/{userId}/password");
        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);

        using var body = JsonDocument.Parse(await reset.Content.ReadAsStringAsync());
        var temporary = body.RootElement.GetProperty("temporaryPassword").GetString();
        Assert.False(string.IsNullOrEmpty(temporary));
        Assert.True(body.RootElement.GetProperty("mustChangePassword").GetBoolean());

        // The password the user chose is gone, and so is the session it was signed in
        // with: a reset is how a compromised account is taken back.
        Assert.Equal(HttpStatusCode.Unauthorized, (await user.GetAsync(MePath)).StatusCode);

        var afterReset = await LoginAsync(TenancyFixture.HostA, email, temporary!);
        var me = await afterReset.GetAsync(MePath);
        using var meBody = JsonDocument.Parse(await me.Content.ReadAsStringAsync());
        Assert.True(meBody.RootElement.GetProperty("user").GetProperty("mustChangePassword").GetBoolean());

        // Gated: the temporary password is good for one thing only.
        Assert.Equal(HttpStatusCode.Forbidden, (await afterReset.GetAsync(UsersPath)).StatusCode);

        // ... and that one thing lifts the gate immediately. The account is still a
        // cashier, so it is now denied on permission instead of on the gate.
        Assert.Equal(HttpStatusCode.NoContent, (await ChangePasswordAsync(afterReset, temporary!, "another chosen password")).StatusCode);

        var cleared = await afterReset.GetAsync(MePath);
        using (var clearedBody = JsonDocument.Parse(await cleared.Content.ReadAsStringAsync()))
        {
            Assert.False(clearedBody.RootElement.GetProperty("user").GetProperty("mustChangePassword").GetBoolean());
        }

        Assert.Equal(HttpStatusCode.Forbidden, (await afterReset.GetAsync(UsersPath)).StatusCode);

        // The temporary password no longer works.
        var stale = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await stale.LoginAsync(email, temporary!)).StatusCode);
    }

    [Fact]
    public async Task Deactivating_A_User_Ends_Its_Sessions_And_Blocks_Login()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        var email = UniqueEmail("deactivate");
        var userId = await CreateUserAsync(owner, email, "cashier");

        var user = await LoginAsync(TenancyFixture.HostA, email, InitialPassword);
        Assert.Equal(HttpStatusCode.OK, (await user.GetAsync(MePath)).StatusCode);

        var deactivated = await owner.PatchJsonAsync($"{UsersPath}/{userId}", new { isActive = false });
        Assert.Equal(HttpStatusCode.OK, deactivated.StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await user.GetAsync(MePath)).StatusCode);

        var again = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        Assert.Equal(HttpStatusCode.Unauthorized, (await again.LoginAsync(email, InitialPassword)).StatusCode);
    }

    [Fact]
    public async Task Changing_Your_Own_Password_Needs_The_Current_One()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        var email = UniqueEmail("self-change");
        await CreateUserAsync(owner, email, "cashier");

        var user = await LoginAsync(TenancyFixture.HostA, email, InitialPassword);

        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await ChangePasswordAsync(user, "not the current password", ChosenPassword)).StatusCode);

        // Too short is refused before anything is touched.
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await ChangePasswordAsync(user, InitialPassword, "short")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await ChangePasswordAsync(user, InitialPassword, ChosenPassword)).StatusCode);

        var relogin = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        Assert.Equal(HttpStatusCode.OK, (await relogin.LoginAsync(email, ChosenPassword)).StatusCode);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await AuthTestClient.Create(_factory, TenancyFixture.HostA).LoginAsync(email, InitialPassword)).StatusCode);
    }

    private static Task<HttpResponseMessage> ChangePasswordAsync(
        AuthTestClient client, string currentPassword, string newPassword) =>
        client.PostJsonAsync(PasswordPath, new { currentPassword, newPassword });

    private async Task<AuthTestClient> LoginAsync(string host, string email, string? password = null)
    {
        var client = AuthTestClient.Create(_factory, host);
        var response = await client.LoginAsync(email, password ?? TenancyFixture.Password);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return client;
    }

    private static async Task<Guid> CreateUserAsync(AuthTestClient client, string email, string role)
    {
        var response = await client.PostJsonAsync(
            UsersPath, new { email, role, password = InitialPassword });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.GetProperty("id").GetGuid();
    }

    private static string UniqueEmail(string prefix) => $"{prefix}-{Guid.NewGuid():N}@acme.test";
}
