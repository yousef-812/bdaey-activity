using System.Net;
using Bdaey.Api.Platform;
using Bdaey.Api.Tests.Identity;
using Bdaey.Api.Tests.Tenancy;
using Xunit;

namespace Bdaey.Api.Tests.Platform;

/// <summary>
/// The host split and the request-forgery checks on the platform side.
///
/// Two things are being proven here, and both are easy to get wrong in a way no
/// functional test notices: a platform route does not exist on a tenant host and a
/// tenant route does not exist on the platform host, and every state-changing platform
/// endpoint actually enforces the CSRF token.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class PlatformHostTests : IClassFixture<TenancyApiFactory>
{
    private readonly TenancyFixture _fixture;
    private readonly TenancyApiFactory _factory;

    public PlatformHostTests(TenancyFixture fixture, TenancyApiFactory factory)
    {
        _fixture = fixture;
        _factory = factory;
    }

    [Fact]
    public async Task The_Two_Hosts_Do_Not_Serve_Each_Others_Routes()
    {
        // A tenant route on the platform host: 404, and no tenant is resolved for it.
        var platform = PlatformTestClient.Create(_factory);
        Assert.Equal(HttpStatusCode.NotFound, (await platform.GetAsync("/api/tenancy/me")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await platform.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await platform.GetAsync("/api/users")).StatusCode);

        // A platform route on a tenant host: 404 as well.
        var tenant = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        Assert.Equal(HttpStatusCode.NotFound, (await tenant.GetAsync(PlatformEndpoints.MePath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await tenant.GetAsync(PlatformEndpoints.LoginPath)).StatusCode);

        // The host-neutral probe answers on both.
        Assert.Equal(HttpStatusCode.OK, (await platform.GetAsync("/health")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await tenant.GetAsync("/health", host: PlatformTestClient.Host)).StatusCode);
    }

    [Fact]
    public async Task Neither_Cookie_Is_Accepted_On_The_Other_Host()
    {
        // A tenant session presented to the platform host.
        var tenant = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        Assert.Equal(
            HttpStatusCode.OK,
            (await tenant.LoginAsync(TenancyFixture.AcmeOwnerEmail, TenancyFixture.Password)).StatusCode);

        var withTenantCookie = PlatformTestClient.Create(_factory);
        withTenantCookie.UseCookie(tenant.Cookie);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await withTenantCookie.GetAsync(PlatformEndpoints.MePath)).StatusCode);

        // A platform session presented to a tenant host. (/api/tenancy/me is the
        // anonymous host probe, so the endpoints that need a session are the ones to ask.)
        var platform = await SignedInAdminAsync();
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await platform.GetAsync("/api/auth/me", host: TenancyFixture.HostA)).StatusCode);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await platform.GetAsync("/api/users", host: TenancyFixture.HostA)).StatusCode);
    }

    [Fact]
    public async Task Every_State_Changing_Platform_Endpoint_Needs_The_Csrf_Token()
    {
        var client = await SignedInAdminAsync();

        var withoutToken = new (string Path, object? Body)[]
        {
            (PlatformEndpoints.LogoutPath, null),
            (PlatformEndpoints.TotpPath, new { code = "123456" }),
            (PlatformEndpoints.TotpSetupPath, null),
            (PlatformEndpoints.TotpConfirmPath, new { code = "123456" }),
        };

        foreach (var (path, body) in withoutToken)
        {
            var response = await client.PostJsonAsync(path, body, withCsrf: false);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        // With the token the same request gets past CSRF: it is refused for its own
        // reason (a wrong code), not with 403.
        var withToken = await client.PostJsonAsync(PlatformEndpoints.TotpPath, new { code = "123456" });
        Assert.NotEqual(HttpStatusCode.Forbidden, withToken.StatusCode);
    }

    /// <summary>An administrator with the second factor confirmed and a full session.</summary>
    private async Task<PlatformTestClient> SignedInAdminAsync()
    {
        var email = PlatformAdminSeeder.UniqueEmail("host");
        await PlatformAdminSeeder.CreateAsync(_fixture, email);

        var client = PlatformTestClient.Create(_factory);
        Assert.Equal(HttpStatusCode.OK, (await client.LoginAsync(email, PlatformAdminSeeder.Password)).StatusCode);

        var setup = await client.PostJsonAsync(PlatformEndpoints.TotpSetupPath);
        Assert.Equal(HttpStatusCode.OK, setup.StatusCode);
        var secret = (await PlatformTestClient.BodyAsync(setup)).GetProperty("secret").GetString()!;

        var code = Totp.Compute(secret, Totp.StepAt(DateTimeOffset.UtcNow));
        var confirm = await client.PostJsonAsync(PlatformEndpoints.TotpConfirmPath, new { code });
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);
        await client.CaptureAsync(confirm);

        return client;
    }
}
