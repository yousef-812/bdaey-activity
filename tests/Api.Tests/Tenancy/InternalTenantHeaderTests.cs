using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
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
    public async Task A_Tenant_Header_Without_The_Secret_Is_Ignored()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Host = "unknown.test";
        client.DefaultRequestHeaders.Add("X-Bdaey-Tenant-Host", TenancyFixture.HostA);

        var response = await client.GetAsync("/api/tenancy/me");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task A_Wrong_Secret_Is_Ignored()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Host = "unknown.test";
        client.DefaultRequestHeaders.Add("X-Bdaey-Tenant-Host", TenancyFixture.HostA);
        client.DefaultRequestHeaders.Add("X-Bdaey-Internal", "not-the-shared-token");

        var response = await client.GetAsync("/api/tenancy/me");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task A_Tenant_Header_With_The_Secret_Resolves_That_Tenant()
    {
        // The factory runs in Development, so the documented development token is the one
        // this process trusts.
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Host = "unknown.test";
        client.DefaultRequestHeaders.Add("X-Bdaey-Tenant-Host", TenancyFixture.HostA);
        client.DefaultRequestHeaders.Add(
            "X-Bdaey-Internal", Bdaey.Api.Tenancy.InternalTenantHeader.DevelopmentDefault);

        var response = await client.GetAsync("/api/tenancy/me");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task The_Header_Cannot_Name_A_Host_That_Is_Not_A_Host()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Host = "unknown.test";
        client.DefaultRequestHeaders.Add("X-Bdaey-Tenant-Host", "acme.test/api/admin");
        client.DefaultRequestHeaders.Add(
            "X-Bdaey-Internal", Bdaey.Api.Tenancy.InternalTenantHeader.DevelopmentDefault);

        var response = await client.GetAsync("/api/tenancy/me");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
