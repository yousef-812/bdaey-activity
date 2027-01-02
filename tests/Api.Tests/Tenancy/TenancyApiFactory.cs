using Bdaey.Api.Identity;
using Bdaey.Api.Tenancy;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Bdaey.Api.Tests.Tenancy;

/// <summary>
/// WebApplicationFactory that injects the tenancy fixture's connection strings
/// via UseSetting, ensuring they're available before Program.cs reads configuration.
/// </summary>
public class TenancyApiFactory : WebApplicationFactory<Program>
{
    private readonly TenancyFixture _fixture;

    public TenancyApiFactory(TenancyFixture fixture)
    {
        _fixture = fixture;
    }

    /// <summary>
    /// Every request from a test client carries the internal token, because the API refuses
    /// anything that does not (InternalOnlyMiddleware). The token is the development
    /// default, which is what the application resolves in this environment.
    ///
    /// A test that needs the refusal creates its own client and removes the header.
    /// </summary>
    protected override void ConfigureClient(HttpClient client)
    {
        base.ConfigureClient(client);
        client.DefaultRequestHeaders.Remove(InternalOnlyMiddleware.HeaderName);
        client.DefaultRequestHeaders.Add(
            InternalOnlyMiddleware.HeaderName, InternalTenantHeader.DevelopmentDefault);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Development, so the app runs with the same defaults a developer gets.
        builder.UseEnvironment(Environments.Development);

        // An explicit CSRF key, the way a deployment sets it, rather than the
        // development default. Long enough to pass the minimum key material check.
        builder.UseSetting("BDAEY_CSRF_KEY", "test-csrf-key-with-at-least-32-bytes-of-material");

        // The development seed never runs in tests: the fixture seeds its own
        // two tenants, and the isolation assertions depend on that exact data.
        builder.UseSetting("BDAEY_SEED_DEV", "0");

        // UseSetting ensures the connection strings are available before Program.cs builds the host.
        builder.UseSetting("ConnectionStrings:App", _fixture.AppConnectionString);
        builder.UseSetting("ConnectionStrings:Migrations", _fixture.OwnerConnectionString);

        // The platform administration: its own role, its own host, its own key.
        builder.UseSetting("ConnectionStrings:Platform", _fixture.PlatformConnectionString);
        builder.UseSetting("BDAEY_PLATFORM_HOST", "admin.localhost");
        builder.UseSetting("BDAEY_SECRETS_KEY", "test-secrets-key-with-at-least-32-bytes-of-material");

        // Every request in a test server comes from one address, so the platform's
        // second-factor budget would be exhausted by the suite itself. The limiter has its
        // own test, on its own factory with the real default.
        builder.UseSetting("Platform:TotpRateLimitPer5Minutes", "1000");

        // Every request in a test server comes from one address, so the storefront's guest
        // limit would be exhausted by the suite itself. The limiter has its own test, on its
        // own factory with the real default.
        builder.UseSetting("Storefront:OrderRateLimitPer10Minutes", "1000");

        // The public signup routes share one budget per host and address, and every test in
        // the suite arrives from the same address. Raised here for the same reason.
        builder.UseSetting("Onboarding:PublicRateLimitPer10Minutes", "1000");
    }
}
