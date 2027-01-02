using System.Net;
using System.Net.Http.Json;
using Bdaey.Api.Tests.Tenancy;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Bdaey.Api.Tests.Identity;

/// <summary>
/// The Origin check no longer compares the browser's Origin with the Host header.
///
/// When a front end on another host proxies the browser's request to the API, Host is the
/// API's own address and says nothing about which host the browser was talking to. The
/// allowlist is the tenant's own domains from the database instead, and the scheme comes
/// from the Origin itself: the API sits behind a TLS-terminating proxy, so its own request
/// scheme is http and comparing the two would refuse every login.
///
/// This replaces ForwardedProtoTests, which asserted the old rule: a login whose
/// X-Forwarded-Proto was missing was refused because the API saw http where the Origin said
/// https. That comparison is gone, so the test that asserted it is gone too. What remains
/// is the property that actually protects a login: an Origin naming a host this tenant does
/// not answer on is refused.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class OriginAllowlistTests : IClassFixture<TenancyApiFactory>
{
    private readonly TenancyApiFactory _factory;

    public OriginAllowlistTests(TenancyApiFactory factory) => _factory = factory;

    [Fact]
    public async Task A_Login_From_The_Tenants_Own_Host_Is_Accepted()
    {
        var response = await LoginAsync($"https://{TenancyFixture.HostA}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task A_Login_From_A_Host_This_Tenant_Does_Not_Answer_On_Is_Refused()
    {
        // The same tenant, the same credentials, an Origin for a host that is not in this
        // tenant's domains: that is a cross-site login attempt.
        var response = await LoginAsync("https://not-this-shop.test");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task A_Login_From_Another_Tenants_Host_Is_Refused()
    {
        // HostB is a real shop, but not this one: a browser on Globex's host must not be
        // able to post a login to Acme's.
        var response = await LoginAsync($"https://{TenancyFixture.HostB}");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    private async Task<HttpResponseMessage> LoginAsync(string origin)
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("http://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = false,
        });

        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login");
        request.Headers.Host = TenancyFixture.HostA;
        request.Headers.Add("Origin", origin);
        request.Content = JsonContent.Create(new
        {
            email = TenancyFixture.AcmeOwnerEmail,
            password = TenancyFixture.Password,
        });

        return await client.SendAsync(request);
    }
}
