using System.Net;
using Xunit;

namespace Bdaey.Api.Tests.Tenancy;

/// <summary>
/// The tenant status gate in TenantMiddleware: a host that resolves to a tenant
/// whose status is not active is refused with 403 before any transaction starts.
/// The client receives the status code only; the tenant id and its status are
/// logged server-side.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class TenantStatusTests : IClassFixture<TenancyApiFactory>
{
    private readonly TenancyApiFactory _factory;

    public TenantStatusTests(TenancyApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Suspended_Tenant_Is_Refused_With_An_Empty_403()
    {
        var suspended = _factory.CreateClient();
        suspended.DefaultRequestHeaders.Host = TenancyFixture.HostSuspended;

        var response = await suspended.GetAsync("/api/tenancy/me");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

        // Status code only: no body, so neither the tenant id nor the status
        // reaches the client.
        var body = await response.Content.ReadAsByteArrayAsync();
        Assert.Empty(body);

        // The same request against an active tenant still works.
        var active = _factory.CreateClient();
        active.DefaultRequestHeaders.Host = TenancyFixture.HostA;
        var activeResponse = await active.GetAsync("/api/tenancy/me");
        Assert.Equal(HttpStatusCode.OK, activeResponse.StatusCode);

        // An unknown host is still a 404, not a 403.
        var unknown = _factory.CreateClient();
        unknown.DefaultRequestHeaders.Host = "unknown.test";
        var unknownResponse = await unknown.GetAsync("/api/tenancy/me");
        Assert.Equal(HttpStatusCode.NotFound, unknownResponse.StatusCode);
    }
}
