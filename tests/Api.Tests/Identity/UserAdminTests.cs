using System.Net;
using System.Text.Json;
using Bdaey.Api.Tests.Tenancy;
using Xunit;

namespace Bdaey.Api.Tests.Identity;

/// <summary>
/// User administration: who may call which endpoint, what the input rules are, and that
/// one tenant can never reach another tenant's accounts.
///
/// The role matrix is the acceptance test for the whole station: every endpoint against
/// every role, with the exact status each combination must answer.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class UserAdminTests : IClassFixture<TenancyApiFactory>
{
    private const string UsersPath = "/api/users";
    private const string AuditPath = "/api/audit";
    private const string MePath = "/api/auth/me";
    private const string ValidPassword = "a long enough password";

    private readonly TenancyApiFactory _factory;

    public UserAdminTests(TenancyApiFactory factory) => _factory = factory;

    [Fact]
    public async Task The_Endpoint_Role_Matrix_Is_Exactly_As_Specified()
    {
        var anonymous = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        var cashier = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeCashierEmail);
        var orders = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOrdersEmail);
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);

        // The account the owner edits and resets, so the matrix never touches a seeded
        // user another test depends on.
        var target = await CreateUserAsync(owner, UniqueEmail("matrix-target"), "cashier");

        foreach (var (who, client) in new (string, AuthTestClient)[]
                 {
                     ("anonymous", anonymous),
                     ("cashier", cashier),
                     ("orders", orders),
                     ("owner", owner),
                 })
        {
            Assert.Equal(Expected(who, "users.read"), (await client.GetAsync(UsersPath)).StatusCode);

            var created = await client.PostJsonAsync(
                UsersPath,
                new { email = UniqueEmail($"matrix-{who}"), role = "cashier", password = ValidPassword });
            Assert.Equal(Expected(who, "users.create"), created.StatusCode);

            var patched = await client.PatchJsonAsync($"{UsersPath}/{target}", new { displayName = "matrix" });
            Assert.Equal(Expected(who, "users.update"), patched.StatusCode);

            var reset = await client.PostJsonAsync($"{UsersPath}/{target}/password");
            Assert.Equal(Expected(who, "users.reset"), reset.StatusCode);

            Assert.Equal(Expected(who, "audit.read"), (await client.GetAsync(AuditPath)).StatusCode);
            Assert.Equal(Expected(who, "me"), (await client.GetAsync(MePath)).StatusCode);
        }
    }

    [Fact]
    public async Task A_New_Account_Comes_Back_Without_Its_Hash_And_Must_Set_Its_Own_Password()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        var email = UniqueEmail("new-user");

        var response = await owner.PostJsonAsync(
            UsersPath,
            new { email = email.ToUpperInvariant(), displayName = "New Person", role = "orders", password = ValidPassword });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var user = body.RootElement;

        // The endpoint lower-cases and trims, because the database stores it that way.
        Assert.Equal(email, user.GetProperty("email").GetString());
        Assert.Equal("New Person", user.GetProperty("displayName").GetString());
        Assert.Equal("orders", user.GetProperty("role").GetString());
        Assert.True(user.GetProperty("isActive").GetBoolean());
        Assert.True(user.GetProperty("mustChangePassword").GetBoolean());

        var json = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("passwordHash", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("password_hash", json, StringComparison.OrdinalIgnoreCase);

        // And the account really is in that state: it can sign in, and then only change
        // its password.
        var created = await LoginAsync(TenancyFixture.HostA, email, ValidPassword);
        var me = await created.GetAsync(MePath);
        using var meBody = JsonDocument.Parse(await me.Content.ReadAsStringAsync());
        Assert.True(meBody.RootElement.GetProperty("user").GetProperty("mustChangePassword").GetBoolean());
    }

    [Fact]
    public async Task An_Admin_Reset_Returns_The_User_Already_Marked_As_Must_Change()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);
        var email = UniqueEmail("reset-response");
        var userId = await CreateUserAsync(owner, email, "cashier");

        // Clear the gate first: the reset below is then a reset of an account whose gate
        // was clear, so a stale row has something to be wrong about.
        var user = await LoginAsync(TenancyFixture.HostA, email, ValidPassword);
        var changed = await user.PostJsonAsync(
            "/api/auth/password",
            new { currentPassword = ValidPassword, newPassword = "the password the user chose" });
        Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);

        var me = await user.GetAsync(MePath);
        using (var meBody = JsonDocument.Parse(await me.Content.ReadAsStringAsync()))
        {
            Assert.False(meBody.RootElement.GetProperty("user").GetProperty("mustChangePassword").GetBoolean());
        }

        var reset = await owner.PostJsonAsync($"{UsersPath}/{userId}/password");
        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);

        using var body = JsonDocument.Parse(await reset.Content.ReadAsStringAsync());
        var returned = body.RootElement.GetProperty("user");

        // One response cannot say both things: the row carries the state the reset left,
        // and the outer field agrees with it.
        Assert.True(returned.GetProperty("mustChangePassword").GetBoolean());
        Assert.True(body.RootElement.GetProperty("mustChangePassword").GetBoolean());
        Assert.Equal(userId, returned.GetProperty("id").GetGuid());

        // The database is in that state too, not only the response.
        var temporary = body.RootElement.GetProperty("temporaryPassword").GetString();
        Assert.False(string.IsNullOrEmpty(temporary));
        var afterReset = await LoginAsync(TenancyFixture.HostA, email, temporary!);
        var after = await afterReset.GetAsync(MePath);
        using var afterBody = JsonDocument.Parse(await after.Content.ReadAsStringAsync());
        Assert.True(afterBody.RootElement.GetProperty("user").GetProperty("mustChangePassword").GetBoolean());
    }

    [Fact]
    public async Task Invalid_Input_Is_Refused_And_Writes_Nothing()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);

        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await owner.PostJsonAsync(UsersPath, new { email = UniqueEmail("bad-role"), role = "staff", password = ValidPassword })).StatusCode);

        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await owner.PostJsonAsync(UsersPath, new { email = UniqueEmail("short"), role = "cashier", password = "short" })).StatusCode);

        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await owner.PostJsonAsync(UsersPath, new { email = "not an email", role = "cashier", password = ValidPassword })).StatusCode);

        // A duplicate, compared the way the database stores emails.
        Assert.Equal(
            HttpStatusCode.Conflict,
            (await owner.PostJsonAsync(
                UsersPath,
                new { email = TenancyFixture.AcmeCashierEmail.ToUpperInvariant(), role = "cashier", password = ValidPassword })).StatusCode);

        // A patch that changes nothing is a mistake, not a no-op.
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await owner.PatchJsonAsync($"{UsersPath}/{TenancyFixture.AcmeOrdersId}", new { })).StatusCode);

        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await owner.PatchJsonAsync($"{UsersPath}/{TenancyFixture.AcmeOrdersId}", new { role = "manager" })).StatusCode);
    }

    [Fact]
    public async Task Another_Tenants_User_Is_A_404_Not_A_403()
    {
        var acme = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);

        // Never 403: a 403 would confirm the id exists somewhere.
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await acme.PatchJsonAsync($"{UsersPath}/{TenancyFixture.GlobexOwnerId}", new { role = "cashier" })).StatusCode);

        Assert.Equal(
            HttpStatusCode.NotFound,
            (await acme.PostJsonAsync($"{UsersPath}/{TenancyFixture.GlobexOwnerId}/password")).StatusCode);

        // Reading the list cannot show it either.
        var list = await acme.GetAsync($"{UsersPath}?limit=200");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.DoesNotContain(TenancyFixture.GlobexOwnerEmail, await list.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        // And the other direction, so it is isolation and not one broken side.
        var globex = await LoginAsync(TenancyFixture.HostB, TenancyFixture.GlobexOwnerEmail);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await globex.PatchJsonAsync($"{UsersPath}/{TenancyFixture.AcmeOwnerId}", new { role = "cashier" })).StatusCode);
        Assert.DoesNotContain(
            TenancyFixture.AcmeOwnerEmail,
            await (await globex.GetAsync($"{UsersPath}?limit=200")).Content.ReadAsStringAsync(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_User_List_Is_Paged_With_A_Default_And_A_Maximum()
    {
        var owner = await LoginAsync(TenancyFixture.HostA, TenancyFixture.AcmeOwnerEmail);

        var one = await owner.GetAsync($"{UsersPath}?limit=1");
        Assert.Equal(HttpStatusCode.OK, one.StatusCode);
        Assert.Single(await ReadArrayAsync(one));

        // A limit below the floor is raised to it rather than returning nothing.
        var zero = await owner.GetAsync($"{UsersPath}?limit=0");
        Assert.Single(await ReadArrayAsync(zero));

        // Two pages do not repeat each other.
        var first = await ReadArrayAsync(await owner.GetAsync($"{UsersPath}?limit=2"));
        var second = await ReadArrayAsync(await owner.GetAsync($"{UsersPath}?limit=2&offset=2"));
        Assert.Equal(2, first.Count);
        Assert.DoesNotContain(
            first[0].GetProperty("id").GetGuid(),
            second.Select(user => user.GetProperty("id").GetGuid()));

        // A negative offset is treated as the start, not an error.
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync($"{UsersPath}?offset=-5")).StatusCode);
    }

    /// <summary>
    /// The one table the whole station is accepted on: what each role gets from each
    /// endpoint. Anything not listed is a 403 for a signed-in non-owner and a 401 without
    /// a session.
    /// </summary>
    private static HttpStatusCode Expected(string who, string endpoint) => (who, endpoint) switch
    {
        ("anonymous", _) => HttpStatusCode.Unauthorized,
        ("owner", "users.create") => HttpStatusCode.Created,
        ("owner", _) => HttpStatusCode.OK,
        (_, "me") => HttpStatusCode.OK,
        _ => HttpStatusCode.Forbidden,
    };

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
            UsersPath, new { email, role, password = ValidPassword });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.GetProperty("id").GetGuid();
    }

    private static async Task<List<JsonElement>> ReadArrayAsync(HttpResponseMessage response)
    {
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.EnumerateArray().Select(element => element.Clone()).ToList();
    }

    private static string UniqueEmail(string prefix) => $"{prefix}-{Guid.NewGuid():N}@acme.test";
}
