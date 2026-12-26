using System.Net;
using Bdaey.Api.Tests.Tenancy;
using Xunit;

namespace Bdaey.Api.Tests.Identity;

/// <summary>
/// Authorization is deny by default: the anonymous list is short and reviewed, and
/// everything else, /api/tenancy/settings included, needs a session. A state-changing
/// request with a session also needs the CSRF token.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class AuthorizationTests : IClassFixture<TenancyApiFactory>
{
    private const string SettingsPath = "/api/tenancy/settings";

    private readonly TenancyApiFactory _factory;
    private readonly TenancyFixture _fixture;

    public AuthorizationTests(TenancyFixture fixture, TenancyApiFactory factory)
    {
        _fixture = fixture;
        _factory = factory;
    }

    [Fact]
    public async Task Settings_Without_A_Session_Is_401_And_With_One_Is_200()
    {
        var anonymous = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        var denied = await anonymous.GetAsync(SettingsPath);
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        Assert.Empty(await denied.Content.ReadAsByteArrayAsync());

        var client = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        Assert.Equal(
            HttpStatusCode.OK,
            (await client.LoginAsync(TenancyFixture.AcmeOwnerEmail, TenancyFixture.Password)).StatusCode);

        var allowed = await client.GetAsync(SettingsPath);
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        Assert.Contains("EGP", await allowed.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Posting_Settings_Needs_The_Csrf_Token()
    {
        const string key = "csrf_probe";
        var client = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        Assert.Equal(
            HttpStatusCode.OK,
            (await client.LoginAsync(TenancyFixture.AcmeOwnerEmail, TenancyFixture.Password)).StatusCode);

        try
        {
            var withoutToken = await client.PostJsonAsync(
                SettingsPath, new { key, value = "no token" }, withCsrf: false);
            Assert.Equal(HttpStatusCode.Forbidden, withoutToken.StatusCode);

            var withToken = await client.PostJsonAsync(SettingsPath, new { key, value = "with token" });
            Assert.Equal(HttpStatusCode.Created, withToken.StatusCode);
        }
        finally
        {
            await TenantDatabase.ExecuteAsync(
                _fixture,
                TenancyFixture.TenantA,
                "delete from tenant_settings where key = @key",
                parameters => parameters.AddWithValue("@key", key));
        }
    }

    [Fact]
    public async Task The_Anonymous_Allowlist_Is_Only_The_Reviewed_Paths()
    {
        var client = AuthTestClient.Create(_factory, TenancyFixture.HostA);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health", host: "localhost")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/", host: "localhost")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/tenancy/me")).StatusCode);

        // Not anonymous: no session, no access.
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(SettingsPath)).StatusCode);
    }

    [Fact]
    public async Task An_Oversized_Login_Body_Is_Refused_Without_A_Content_Length()
    {
        var client = AuthTestClient.Create(_factory, TenancyFixture.HostA);

        // Valid JSON, over the 4 KB cap, sent chunked so Content-Length is absent: the
        // cap is enforced while reading, so the size cannot be hidden by leaving the
        // length out.
        var body = "{\"email\":\"" + TenancyFixture.AcmeOwnerEmail + "\",\"password\":\""
            + new string('x', 5000) + "\"}";
        Assert.True(body.Length > 4096);

        var response = await client.PostUndeclaredLengthJsonAsync("/api/auth/login", body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task The_Settings_List_Is_Paged_With_A_Default_And_A_Maximum()
    {
        var client = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        Assert.Equal(
            HttpStatusCode.OK,
            (await client.LoginAsync(TenancyFixture.AcmeOwnerEmail, TenancyFixture.Password)).StatusCode);

        try
        {
            // Three extra rows, written as the app user inside a tenant transaction.
            await TenantDatabase.ExecuteAsync(
                _fixture,
                TenancyFixture.TenantA,
                """
                insert into tenant_settings (tenant_id, "key", "value") values
                  ('11111111-1111-1111-1111-111111111111', 'page_a', '"a"'::jsonb),
                  ('11111111-1111-1111-1111-111111111111', 'page_b', '"b"'::jsonb),
                  ('11111111-1111-1111-1111-111111111111', 'page_c', '"c"'::jsonb)
                """);

            var firstPage = await ReadSettingKeysAsync(client, "?limit=2");
            Assert.Equal(2, firstPage.Count);

            var secondPage = await ReadSettingKeysAsync(client, "?limit=2&offset=2");
            Assert.Equal(2, secondPage.Count);

            // Two pages, no overlap: offset moves the window instead of repeating it.
            Assert.Empty(firstPage.Intersect(secondPage, StringComparer.Ordinal));

            // A limit below one is clamped rather than honoured as zero.
            Assert.Single(await ReadSettingKeysAsync(client, "?limit=0"));

            // A huge limit is accepted and capped, and every row still fits here.
            Assert.Equal(4, (await ReadSettingKeysAsync(client, "?limit=100000")).Count);
        }
        finally
        {
            await TenantDatabase.ExecuteAsync(
                _fixture,
                TenancyFixture.TenantA,
                "delete from tenant_settings where key like 'page_%'");
        }
    }

    private static async Task<List<string>> ReadSettingKeysAsync(AuthTestClient client, string query)
    {
        var response = await client.GetAsync(SettingsPath + query);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement
            .EnumerateArray()
            .Select(setting => setting.GetProperty("key").GetString()!)
            .ToList();
    }

    [Fact]
    public async Task Login_Requires_Json_And_A_Matching_Origin()
    {
        var client = AuthTestClient.Create(_factory, TenancyFixture.HostA);

        // A form post is not a login: the credentials are never read.
        var form = await client.PostFormAsync(
            "/api/auth/login",
            $"email={TenancyFixture.AcmeOwnerEmail}&password={TenancyFixture.Password}");
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, form.StatusCode);
        Assert.False(form.Headers.Contains("Set-Cookie"));

        // An Origin for another host is a cross-site login attempt.
        var crossSite = await client.LoginAsync(
            TenancyFixture.AcmeOwnerEmail, TenancyFixture.Password, origin: "https://globex.test");
        Assert.Equal(HttpStatusCode.Forbidden, crossSite.StatusCode);
        Assert.False(crossSite.Headers.Contains("Set-Cookie"));

        // The same request from this host works.
        var sameSite = await client.LoginAsync(
            TenancyFixture.AcmeOwnerEmail, TenancyFixture.Password, origin: $"https://{TenancyFixture.HostA}");
        Assert.Equal(HttpStatusCode.OK, sameSite.StatusCode);
    }
}
