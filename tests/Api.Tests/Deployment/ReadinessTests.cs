using System.Net;
using Bdaey.Api.Tests.Identity;
using Bdaey.Api.Tests.Platform;
using Bdaey.Api.Tests.Tenancy;
using Xunit;

namespace Bdaey.Api.Tests.Deployment;

/// <summary>
/// The probes and the headers: /health is the process, /ready is the database and the
/// schema, and every response carries the headers a browser needs from an API.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class ReadinessTests : IClassFixture<TenancyApiFactory>
{
    private readonly TenancyApiFactory _factory;

    public ReadinessTests(TenancyApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Ready_Answers_With_The_Applied_Migration_On_Both_Hosts()
    {
        var tenant = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        var ready = await tenant.GetAsync("/ready");
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);

        var body = await ready.Content.ReadAsStringAsync();
        Assert.Contains("\"status\":\"ready\"", body, StringComparison.Ordinal);
        // The schema is at a migration, and the probe says which.
        Assert.Contains("schema", body, StringComparison.Ordinal);
        Assert.DoesNotContain("\"schema\":null", body, StringComparison.Ordinal);

        var platform = PlatformTestClient.Create(_factory);
        Assert.Equal(HttpStatusCode.OK, (await platform.GetAsync("/ready")).StatusCode);
    }

    [Fact]
    public async Task Every_Response_Carries_The_Security_Headers()
    {
        var client = AuthTestClient.Create(_factory, TenancyFixture.HostA);

        foreach (var response in new[]
                 {
                     await client.GetAsync("/health"),
                     await client.GetAsync("/api/auth/me"),          // 401
                     await client.GetAsync("/api/tenancy/me", host: "unknown.test"), // 404
                 })
        {
            Assert.Equal("nosniff", Header(response, "X-Content-Type-Options"));
            Assert.Equal("DENY", Header(response, "X-Frame-Options"));
            Assert.Equal("no-referrer", Header(response, "Referrer-Policy"));
            Assert.Contains("default-src 'none'", Header(response, "Content-Security-Policy"), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Hsts_Is_Absent_In_Development()
    {
        // The tests run in Development, where pinning a plain-HTTP developer machine to
        // HTTPS for a year would be a trap.
        var client = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        var response = await client.GetAsync("/health");
        Assert.False(response.Headers.Contains("Strict-Transport-Security"));
    }

    private static string Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) ? string.Join(",", values) : string.Empty;
}
