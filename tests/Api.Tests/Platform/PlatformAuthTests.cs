using System.Net;
using Bdaey.Api.Platform;
using Bdaey.Api.Tests.Tenancy;
using Xunit;

namespace Bdaey.Api.Tests.Platform;

/// <summary>
/// The two-factor flow end to end: the password step alone gets nothing, the TOTP step
/// completes it, a code cannot be replayed, a recovery code works once, and the lockout
/// covers both factors.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class PlatformAuthTests : IClassFixture<TenancyApiFactory>
{
    private readonly TenancyFixture _fixture;
    private readonly TenancyApiFactory _factory;

    public PlatformAuthTests(TenancyFixture fixture, TenancyApiFactory factory)
    {
        _fixture = fixture;
        _factory = factory;
    }

    [Fact]
    public async Task A_Password_Only_Session_Reaches_Nothing_But_The_Second_Factor()
    {
        var email = PlatformAdminSeeder.UniqueEmail("password-only");
        await PlatformAdminSeeder.CreateAsync(_fixture, email);

        var client = PlatformTestClient.Create(_factory);
        var login = await client.LoginAsync(email, PlatformAdminSeeder.Password);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        // The session exists, and it is worth nothing yet.
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(PlatformEndpoints.MePath)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/platform/audit")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/platform/tenants")).StatusCode);

        // The two things it may do: set up the second factor, and log out.
        var setup = await client.PostJsonAsync(PlatformEndpoints.TotpSetupPath);
        Assert.Equal(HttpStatusCode.OK, setup.StatusCode);

        var logout = await client.PostJsonAsync(PlatformEndpoints.LogoutPath);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
    }

    [Fact]
    public async Task The_Second_Factor_Completes_The_Session_And_Replaces_Its_Token()
    {
        var email = PlatformAdminSeeder.UniqueEmail("complete");
        await PlatformAdminSeeder.CreateAsync(_fixture, email);

        var client = PlatformTestClient.Create(_factory);
        Assert.Equal(HttpStatusCode.OK, (await client.LoginAsync(email, PlatformAdminSeeder.Password)).StatusCode);

        var halfAuthenticated = client.Cookie;
        Assert.NotNull(halfAuthenticated);

        var (secret, codes) = await CompleteSetupAsync(client);
        Assert.Equal(10, codes.Count);

        // The session is now a full one.
        var me = await client.GetAsync(PlatformEndpoints.MePath);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        var body = await PlatformTestClient.BodyAsync(me);
        Assert.True(body.GetProperty("admin").GetProperty("mfaPassed").GetBoolean());
        Assert.True(body.GetProperty("admin").GetProperty("totpConfirmed").GetBoolean());

        // The token from before the second factor is dead.
        var replay = PlatformTestClient.Create(_factory);
        replay.UseCookie(halfAuthenticated);
        Assert.Equal(HttpStatusCode.Unauthorized, (await replay.GetAsync(PlatformEndpoints.MePath)).StatusCode);

        Assert.False(string.IsNullOrEmpty(secret));
    }

    [Fact]
    public async Task A_Code_Works_Once_Even_When_It_Arrives_Twice_At_Once()
    {
        var email = PlatformAdminSeeder.UniqueEmail("replay");
        await PlatformAdminSeeder.CreateAsync(_fixture, email);

        var setupClient = PlatformTestClient.Create(_factory);
        Assert.Equal(HttpStatusCode.OK, (await setupClient.LoginAsync(email, PlatformAdminSeeder.Password)).StatusCode);
        var (secret, _) = await CompleteSetupAsync(setupClient);

        // Two independent password-only sessions, so both requests authenticate and the
        // step check is what has to decide.
        var first = PlatformTestClient.Create(_factory);
        Assert.Equal(HttpStatusCode.OK, (await first.LoginAsync(email, PlatformAdminSeeder.Password)).StatusCode);
        var second = PlatformTestClient.Create(_factory);
        Assert.Equal(HttpStatusCode.OK, (await second.LoginAsync(email, PlatformAdminSeeder.Password)).StatusCode);

        var code = Totp.Compute(secret, Totp.StepAt(DateTimeOffset.UtcNow) + 1);

        var responses = await Task.WhenAll(
            first.PostJsonAsync(PlatformEndpoints.TotpPath, new { code }),
            second.PostJsonAsync(PlatformEndpoints.TotpPath, new { code }));

        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.OK);
        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task A_Wrong_Code_Is_Refused_And_Five_Of_Them_Lock_The_Account()
    {
        var email = PlatformAdminSeeder.UniqueEmail("totp-lockout");
        await PlatformAdminSeeder.CreateAsync(_fixture, email);

        var setupClient = PlatformTestClient.Create(_factory);
        Assert.Equal(HttpStatusCode.OK, (await setupClient.LoginAsync(email, PlatformAdminSeeder.Password)).StatusCode);
        var (secret, _) = await CompleteSetupAsync(setupClient);

        var client = PlatformTestClient.Create(_factory);
        Assert.Equal(HttpStatusCode.OK, (await client.LoginAsync(email, PlatformAdminSeeder.Password)).StatusCode);

        for (var attempt = 0; attempt < 5; attempt++)
        {
            var wrong = await client.PostJsonAsync(PlatformEndpoints.TotpPath, new { code = "000000" });
            Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        }

        // The second step is locked: even the correct code is refused. The setup consumed
        // the current step, so this is the next one.
        var code = Totp.Compute(secret, Totp.StepAt(DateTimeOffset.UtcNow) + 1);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await client.PostJsonAsync(PlatformEndpoints.TotpPath, new { code })).StatusCode);

        // The password is not locked, and that is on purpose: the code has its own counter
        // and its own lock, so a correct password starts a session that still cannot get
        // past the second step. Locking the password too would turn five bad codes into a
        // denial of service against the administrator who owns the account.
        var relogin = PlatformTestClient.Create(_factory);
        Assert.Equal(
            HttpStatusCode.OK,
            (await relogin.LoginAsync(email, PlatformAdminSeeder.Password)).StatusCode);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await relogin.PostJsonAsync(PlatformEndpoints.TotpPath, new { code })).StatusCode);
    }

    [Fact]
    public async Task A_Wrong_Password_Locks_The_Account_Too()
    {
        var email = PlatformAdminSeeder.UniqueEmail("password-lockout");
        await PlatformAdminSeeder.CreateAsync(_fixture, email);

        var client = PlatformTestClient.Create(_factory);
        for (var attempt = 0; attempt < 5; attempt++)
        {
            Assert.Equal(
                HttpStatusCode.Unauthorized,
                (await client.LoginAsync(email, "the wrong password entirely")).StatusCode);
        }

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await client.LoginAsync(email, PlatformAdminSeeder.Password)).StatusCode);

        Assert.NotNull(await PlatformAdminSeeder.ReadAsync<DateTime?>(_fixture, await AdminIdAsync(email), "locked_until"));
    }

    [Fact]
    public async Task A_Recovery_Code_Completes_The_Session_Once()
    {
        var email = PlatformAdminSeeder.UniqueEmail("recovery");
        await PlatformAdminSeeder.CreateAsync(_fixture, email);

        var setupClient = PlatformTestClient.Create(_factory);
        Assert.Equal(HttpStatusCode.OK, (await setupClient.LoginAsync(email, PlatformAdminSeeder.Password)).StatusCode);
        var (_, codes) = await CompleteSetupAsync(setupClient);

        var client = PlatformTestClient.Create(_factory);
        Assert.Equal(HttpStatusCode.OK, (await client.LoginAsync(email, PlatformAdminSeeder.Password)).StatusCode);

        var first = await client.PostJsonAsync(PlatformEndpoints.TotpPath, new { recoveryCode = codes[0] });
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        var second = PlatformTestClient.Create(_factory);
        Assert.Equal(HttpStatusCode.OK, (await second.LoginAsync(email, PlatformAdminSeeder.Password)).StatusCode);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await second.PostJsonAsync(PlatformEndpoints.TotpPath, new { recoveryCode = codes[0] })).StatusCode);
    }

    [Fact]
    public async Task Logging_Out_Ends_The_Session()
    {
        var email = PlatformAdminSeeder.UniqueEmail("logout");
        await PlatformAdminSeeder.CreateAsync(_fixture, email);

        var client = PlatformTestClient.Create(_factory);
        Assert.Equal(HttpStatusCode.OK, (await client.LoginAsync(email, PlatformAdminSeeder.Password)).StatusCode);
        await CompleteSetupAsync(client);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(PlatformEndpoints.MePath)).StatusCode);

        var cookie = client.Cookie;
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostJsonAsync(PlatformEndpoints.LogoutPath)).StatusCode);

        var replay = PlatformTestClient.Create(_factory);
        replay.UseCookie(cookie);
        Assert.Equal(HttpStatusCode.Unauthorized, (await replay.GetAsync(PlatformEndpoints.MePath)).StatusCode);
    }

    /// <summary>
    /// Drives the real setup flow: start it, read the secret the API returns, confirm with
    /// a code from it. Returns the secret and the recovery codes.
    /// </summary>
    private static async Task<(string Secret, List<string> Codes)> CompleteSetupAsync(PlatformTestClient client)
    {
        var setup = await client.PostJsonAsync(PlatformEndpoints.TotpSetupPath);
        Assert.Equal(HttpStatusCode.OK, setup.StatusCode);
        var secret = (await PlatformTestClient.BodyAsync(setup)).GetProperty("secret").GetString()!;

        var code = Totp.Compute(secret, Totp.StepAt(DateTimeOffset.UtcNow));
        var confirm = await client.PostJsonAsync(PlatformEndpoints.TotpConfirmPath, new { code });
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);

        var body = await PlatformTestClient.BodyAsync(confirm);
        var codes = body.GetProperty("recoveryCodes").EnumerateArray().Select(item => item.GetString()!).ToList();

        // Confirming rotates the token, so the client has to take the new one.
        await client.CaptureAsync(confirm);

        return (secret, codes);
    }

    private async Task<Guid> AdminIdAsync(string email)
    {
        await using var connection = new Npgsql.NpgsqlConnection(_fixture.PlatformConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "select id from platform_admins where email = @email";
        command.Parameters.AddWithValue("@email", email.ToLowerInvariant());
        return (Guid)(await command.ExecuteScalarAsync())!;
    }
}
