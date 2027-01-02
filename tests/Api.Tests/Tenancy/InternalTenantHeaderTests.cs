using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Bdaey.Api.Tests.Tenancy;

/// <summary>
/// The one way a tenant can be named without a Host header, and the conditions on it.
///
/// The storefront renders on the server, where the fetch drops a Host header, so it sends
/// the tenant in <c>X-Bdaey-Tenant-Host</c>. That header must be worthless to anyone who
/// does not hold the shared token: a browser that could set it would be choosing a tenant,
/// which is the whole isolation rule.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class InternalTenantHeaderTests : IClassFixture<TenancyApiFactory>
{
    private readonly TenancyApiFactory _factory;

    public InternalTenantHeaderTests(TenancyApiFactory factory) => _factory = factory;

    [Fact]
    public async Task A_Tenant_Header_Without_The_Secret_Is_Refused()
    {
        // The header alone is worth nothing: without the shared token the request never
        // reaches tenant resolution at all.
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Remove("X-Bdaey-Internal");
        client.DefaultRequestHeaders.Host = "unknown.test";
        client.DefaultRequestHeaders.Add("X-Bdaey-Tenant-Host", TenancyFixture.HostA);

        var response = await client.GetAsync("/api/tenancy/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task A_Wrong_Secret_Is_Ignored()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Remove("X-Bdaey-Internal");
        client.DefaultRequestHeaders.Host = "unknown.test";
        client.DefaultRequestHeaders.Add("X-Bdaey-Tenant-Host", TenancyFixture.HostA);
        client.DefaultRequestHeaders.Add("X-Bdaey-Internal", "not-the-shared-token");

        var response = await client.GetAsync("/api/tenancy/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task A_Tenant_Header_With_The_Secret_Resolves_That_Tenant()
    {
        // The factory runs in Development, so the documented development token is the one
        // this process trusts.
        // The factory already puts the development token on the client; the header below is
        // the claim that token makes trustworthy.
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Host = "unknown.test";
        client.DefaultRequestHeaders.Add("X-Bdaey-Tenant-Host", TenancyFixture.HostA);

        var response = await client.GetAsync("/api/tenancy/me");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("short")]
    [InlineData("four")]
    public void A_Token_Shorter_Than_Thirty_Two_Bytes_Is_Refused(string token)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["BDAEY_INTERNAL_TOKEN"] = token })
            .Build();

        var refused = Assert.Throws<InvalidOperationException>(
            () => { _ = Bdaey.Api.Tenancy.InternalTenantHeader.ResolveToken(configuration, isDevelopment: false); });

        Assert.Contains("at least 32", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_Published_Development_Token_Is_Refused_Outside_Development()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["BDAEY_INTERNAL_TOKEN"] = Bdaey.Api.Tenancy.InternalTenantHeader.DevelopmentDefault,
            })
            .Build();

        Assert.Throws<InvalidOperationException>(
            () => { _ = Bdaey.Api.Tenancy.InternalTenantHeader.ResolveToken(configuration, isDevelopment: false); });
    }

    [Fact]
    public void A_Missing_Token_Is_Refused_Outside_Development()
    {
        var configuration = new ConfigurationBuilder().Build();

        Assert.Throws<InvalidOperationException>(
            () => { _ = Bdaey.Api.Tenancy.InternalTenantHeader.ResolveToken(configuration, isDevelopment: false); });
    }

    [Fact]
    public async Task The_Header_Cannot_Name_A_Host_That_Is_Not_A_Host()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Host = "unknown.test";
        // The factory already puts the token on the client; adding it again would send the
        // header twice and the value would no longer match.
        client.DefaultRequestHeaders.Add("X-Bdaey-Tenant-Host", "acme.test/api/admin");

        var response = await client.GetAsync("/api/tenancy/me");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
