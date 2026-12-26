using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Bdaey.Api.Tests.Tenancy;

/// <summary>
/// WebApplicationFactory that injects the tenancy fixture's connection strings
/// via UseSetting, ensuring they're available before Program.cs reads configuration.
/// </summary>
public sealed class TenancyApiFactory : WebApplicationFactory<Program>
{
    private readonly TenancyFixture _fixture;

    public TenancyApiFactory(TenancyFixture fixture)
    {
        _fixture = fixture;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Run as the test/development environment so the temporary /settings
        // probe endpoints (gated on IsDevelopment) are mapped during tests.
        builder.UseEnvironment(Environments.Development);

        // The development seed never runs in tests: the fixture seeds its own
        // two tenants, and the isolation assertions depend on that exact data.
        builder.UseSetting("BDAEY_SEED_DEV", "0");

        // UseSetting ensures the connection strings are available before Program.cs builds the host.
        builder.UseSetting("ConnectionStrings:App", _fixture.AppConnectionString);
        builder.UseSetting("ConnectionStrings:Migrations", _fixture.OwnerConnectionString);
    }
}
