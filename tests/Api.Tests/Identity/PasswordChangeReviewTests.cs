using System.Net;
using Bdaey.Api.Identity;
using Bdaey.Api.Tests.Tenancy;
using Xunit;

namespace Bdaey.Api.Tests.Identity;

/// <summary>
/// The five findings from the 3.2b review, one test each: a must-change session can still log
/// in, a password change ends the other sessions, the same password twice is refused, guessing
/// the current password is limited and leaves a trail, and neither password path accepts a
/// password longer than login will take.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class PasswordChangeReviewTests : IClassFixture<TenancyApiFactory>
{
    private const string UsersPath = "/api/users";
    private const string PasswordPath = "/api/auth/password";
    private const string MePath = "/api/auth/me";
    private const string NewPassword = "a brand new password 1";

    private readonly TenancyApiFactory _factory;

    public PasswordChangeReviewTests(TenancyApiFactory factory) => _factory = factory;

    [Fact]
    public async Task A_Must_Change_Session_Can_Still_Log_In()
    {
        var owner = await LoginAsync(TenancyFixture.AcmeOwnerEmail);
        var (email, temporary) = await CreateTemporaryUserAsync(owner);

        var first = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        Assert.Equal(HttpStatusCode.OK, (await first.LoginAsync(email, temporary)).StatusCode);
        Assert.Equal("true", await MustChangeAsync(first));

        // The same browser signs in as someone else while the must-change cookie is still
        // there: the gate must not answer 403 for a login.
        var second = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        second.UseCookie(first.Cookie!);
        var login = await second.LoginAsync(TenancyFixture.AcmeOwnerEmail, TenancyFixture.Password);

        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.Equal("false", await MustChangeAsync(second));
    }

    [Fact]
    public async Task A_Password_Change_Ends_The_Other_Sessions_And_Keeps_This_One()
    {
        var owner = await LoginAsync(TenancyFixture.AcmeOwnerEmail);
        var (email, temporary) = await CreateTemporaryUserAsync(owner);

        var changing = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        Assert.Equal(HttpStatusCode.OK, (await changing.LoginAsync(email, temporary)).StatusCode);

        var other = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        Assert.Equal(HttpStatusCode.OK, (await other.LoginAsync(email, temporary)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await other.GetAsync(MePath)).StatusCode);

        var changed = await changing.PostJsonAsync(PasswordPath, new { currentPassword = temporary, newPassword = NewPassword });
        Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);

        // The session that made the change is still signed in...
        Assert.Equal(HttpStatusCode.OK, (await changing.GetAsync(MePath)).StatusCode);
        // ...and the one that did not is not.
        Assert.Equal(HttpStatusCode.Unauthorized, (await other.GetAsync(MePath)).StatusCode);
    }

    [Fact]
    public async Task The_Same_Password_Twice_Is_Refused()
    {
        var owner = await LoginAsync(TenancyFixture.AcmeOwnerEmail);
        var (email, temporary) = await CreateTemporaryUserAsync(owner);

        var user = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        Assert.Equal(HttpStatusCode.OK, (await user.LoginAsync(email, temporary)).StatusCode);

        var same = await user.PostJsonAsync(PasswordPath, new { currentPassword = temporary, newPassword = temporary });
        Assert.Equal(HttpStatusCode.BadRequest, same.StatusCode);

        // And the account is still marked: the way out of the state is a different password.
        Assert.Equal("true", await MustChangeAsync(user));
    }

    [Fact]
    public async Task Guessing_The_Current_Password_Is_Limited_And_Leaves_A_Trail()
    {
        var owner = await LoginAsync(TenancyFixture.AcmeOwnerEmail);
        var (email, temporary) = await CreateTemporaryUserAsync(owner);

        var attacker = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        Assert.Equal(HttpStatusCode.OK, (await attacker.LoginAsync(email, temporary)).StatusCode);

        var statuses = new List<HttpStatusCode>();
        for (var attempt = 0; attempt < 6; attempt++)
        {
            statuses.Add((await attacker.PostJsonAsync(
                PasswordPath, new { currentPassword = "wrong password " + attempt, newPassword = NewPassword })).StatusCode);
        }

        Assert.Equal(HttpStatusCode.BadRequest, statuses[0]);
        Assert.Contains(HttpStatusCode.TooManyRequests, statuses);

        // Each failed attempt that reached the store is in the trail: the counter is a count
        // of audit rows, and the rows survive the 400 that produced them.
        var audit = await owner.GetAsync("/api/audit?limit=200");
        Assert.Equal(HttpStatusCode.OK, audit.StatusCode);
        var body = await audit.Content.ReadAsStringAsync();
        Assert.Contains("auth.password_change_failed", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_Password_Longer_Than_Login_Accepts_Is_Refused_On_Both_Paths()
    {
        var owner = await LoginAsync(TenancyFixture.AcmeOwnerEmail);
        var (email, temporary) = await CreateTemporaryUserAsync(owner);
        var tooLong = new string('a', IdentityEndpoints.MaxPasswordLength + 1);

        var user = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        Assert.Equal(HttpStatusCode.OK, (await user.LoginAsync(email, temporary)).StatusCode);

        var changed = await user.PostJsonAsync(PasswordPath, new { currentPassword = temporary, newPassword = tooLong });
        Assert.Equal(HttpStatusCode.BadRequest, changed.StatusCode);

        var created = await owner.PostJsonAsync(UsersPath, new
        {
            email = $"long-{Guid.NewGuid():N}"[..24] + "@acme.test",
            role = "cashier",
            password = tooLong,
        });
        Assert.Equal(HttpStatusCode.BadRequest, created.StatusCode);
    }

    private async Task<AuthTestClient> LoginAsync(string email)
    {
        var client = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        Assert.Equal(HttpStatusCode.OK, (await client.LoginAsync(email, TenancyFixture.Password)).StatusCode);
        return client;
    }

    /// <summary>
    /// A fresh cashier on a password the owner chose, which is what create does: the account
    /// is marked must_change_password, and the person signs in with what the owner handed over.
    /// </summary>
    private async Task<(string Email, string Temporary)> CreateTemporaryUserAsync(AuthTestClient owner)
    {
        const string temporary = "a temporary password 1";
        var email = $"review-{Guid.NewGuid():N}"[..26] + "@acme.test";
        var created = await owner.PostJsonAsync(UsersPath, new
        {
            email,
            role = "cashier",
            password = temporary,
        });

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        return (email, temporary);
    }

    private static async Task<string?> MustChangeAsync(AuthTestClient client)
    {
        var me = await client.GetAsync(MePath);
        var body = await me.Content.ReadAsStringAsync();
        Assert.True(me.IsSuccessStatusCode, $"/api/auth/me answered {(int)me.StatusCode}: {body}");

        using var document = System.Text.Json.JsonDocument.Parse(body);
        var user = document.RootElement.GetProperty("user");
        Assert.True(
            user.TryGetProperty("mustChangePassword", out var flag),
            $"/api/auth/me has no mustChangePassword: {body}");

        return flag.GetBoolean() ? "true" : "false";
    }
}
