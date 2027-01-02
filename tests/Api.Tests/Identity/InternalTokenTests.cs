using System.Net;
using Bdaey.Api.Identity;
using Bdaey.Api.Tests.Tenancy;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Bdaey.Api.Tests.Identity;

/// <summary>
/// The API is not browser-facing: every request must carry the shared internal token that
/// the front end adds, and /health and /ready are the only exceptions.
///
/// The test client adds the token to every request (see TenancyApiFactory), so each case
/// here builds its own client and removes it.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class InternalTokenTests : IClassFixture<TenancyApiFactory>
{
    private readonly TenancyApiFactory _factory;

    public InternalTokenTests(TenancyApiFactory factory) => _factory = factory;

    [Fact]
    public async Task A_Tenant_Request_Without_The_Token_Is_Refused()
    {
        var response = await SendAsync("/api/tenancy/me", TenancyFixture.HostA, withToken: false);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task A_Tenant_Request_With_The_Token_Is_Served()
    {
        var response = await SendAsync("/api/tenancy/me", TenancyFixture.HostA, withToken: true);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task The_Health_Probe_Answers_Without_The_Token()
    {
        var response = await SendAsync("/health", TenancyFixture.HostA, withToken: false);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task The_Readiness_Probe_Answers_Without_The_Token()
    {
        var response = await SendAsync("/ready", TenancyFixture.HostA, withToken: false);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task A_Wrong_Token_Is_Refused_Like_A_Missing_One()
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Remove(InternalOnlyMiddleware.HeaderName);
        client.DefaultRequestHeaders.Add(
            InternalOnlyMiddleware.HeaderName, "the-wrong-token-but-long-enough-to-look-real");

        var request = new HttpRequestMessage(HttpMethod.Get, "/api/tenancy/me");
        request.Headers.Host = TenancyFixture.HostA;

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private async Task<HttpResponseMessage> SendAsync(string path, string host, bool withToken)
    {
        var client = CreateClient();
        if (!withToken)
        {
            client.DefaultRequestHeaders.Remove(InternalOnlyMiddleware.HeaderName);
        }

        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Host = host;

        return await client.SendAsync(request);
    }

    private HttpClient CreateClient() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = false,
        });
}
