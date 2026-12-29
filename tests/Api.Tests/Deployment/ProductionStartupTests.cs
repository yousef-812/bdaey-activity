using Bdaey.Api.Tests.Tenancy;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Bdaey.Api.Tests.Deployment;

/// <summary>
/// A production deployment must refuse to start when something it needs is missing. Each
/// case here removes exactly one setting and expects the host to fail, so a deployment
/// that forgets a secret fails at start rather than on the first request that needs it.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class ProductionStartupTests : IClassFixture<TenancyFixture>
{
    private const string CsrfKey = "a production csrf key with at least 32 bytes";
    private const string SecretsKey = "a production secrets key with at least 32 bytes";
    private const string PlatformHost = "admin.example.com";
    private const string InternalToken = "a production internal token with at least 32 bytes";

    private readonly TenancyFixture _fixture;

    public ProductionStartupTests(TenancyFixture fixture) => _fixture = fixture;

    [Fact]
    public void Missing_The_Csrf_Key_Stops_The_Start()
    {
        var message = StartAndCaptureFailure(settings => settings.Remove("BDAEY_CSRF_KEY"));
        Assert.Contains("BDAEY_CSRF_KEY", message, StringComparison.Ordinal);
    }

    [Fact]
    public void Missing_The_Secrets_Key_Stops_The_Start()
    {
        var message = StartAndCaptureFailure(settings => settings.Remove("BDAEY_SECRETS_KEY"));
        Assert.Contains("BDAEY_SECRETS_KEY", message, StringComparison.Ordinal);
    }

    [Fact]
    public void Missing_The_Internal_Token_Stops_The_Start()
    {
        var message = StartAndCaptureFailure(settings => settings.Remove("BDAEY_INTERNAL_TOKEN"));
        Assert.Contains("BDAEY_INTERNAL_TOKEN", message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_Short_Internal_Token_Stops_The_Start()
    {
        var message = StartAndCaptureFailure(settings => settings["BDAEY_INTERNAL_TOKEN"] = "four");
        Assert.Contains("BDAEY_INTERNAL_TOKEN", message, StringComparison.Ordinal);
    }

    [Fact]
    public void Missing_The_Platform_Host_Stops_The_Start()
    {
        var message = StartAndCaptureFailure(settings => settings.Remove("BDAEY_PLATFORM_HOST"));
        Assert.Contains("BDAEY_PLATFORM_HOST", message, StringComparison.Ordinal);
    }

    [Fact]
    public void Missing_The_App_Connection_Stops_The_Start()
    {
        var message = StartAndCaptureFailure(settings => settings.Remove("ConnectionStrings:App"));
        Assert.Contains("ConnectionStrings:App", message, StringComparison.Ordinal);
    }

    [Fact]
    public void Missing_The_Platform_Connection_Stops_The_Start()
    {
        var message = StartAndCaptureFailure(settings => settings.Remove("ConnectionStrings:Platform"));
        Assert.Contains("ConnectionStrings:Platform", message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_Published_Development_Default_Is_Refused()
    {
        var message = StartAndCaptureFailure(settings =>
            settings["BDAEY_CSRF_KEY"] = "bdaey-development-csrf-key-not-a-secret");
        Assert.Contains("BDAEY_CSRF_KEY", message, StringComparison.Ordinal);
    }

    [Fact]
    public void With_Everything_Present_The_Application_Starts_And_Reports_Ready()
    {
        using var factory = CreateFactory(_ => { });
        var client = factory.CreateClient();

        var ready = client.GetAsync("/ready").GetAwaiter().GetResult();
        Assert.Equal(System.Net.HttpStatusCode.OK, ready.StatusCode);
    }

    /// <summary>
    /// Starts the application in Production with one setting removed and returns what it
    /// said. A startup failure surfaces as an exception from the factory, sometimes
    /// wrapped, so the messages are flattened.
    /// </summary>
    private string StartAndCaptureFailure(Action<Dictionary<string, string>> remove)
    {
        try
        {
            using var factory = CreateFactory(remove);
            factory.CreateClient();
        }
        catch (Exception exception)
        {
            var messages = new List<string>();
            for (var current = exception; current is not null; current = current.InnerException)
            {
                messages.Add(current.Message);
            }

            return string.Join(" | ", messages);
        }

        Assert.Fail("The application started in Production with a required setting missing.");
        return string.Empty;
    }

    private WebApplicationFactory<Program> CreateFactory(Action<Dictionary<string, string>> change) =>
        new ProductionFactory(_fixture, change);

    /// <summary>
    /// The production host with a complete set of settings, then whatever the test
    /// changes. The connection strings point at the fixture's container so the positive
    /// case can answer /ready.
    /// </summary>
    private sealed class ProductionFactory : WebApplicationFactory<Program>
    {
        private readonly TenancyFixture _fixture;
        private readonly Action<Dictionary<string, string>> _change;

        public ProductionFactory(TenancyFixture fixture, Action<Dictionary<string, string>> change)
        {
            _fixture = fixture;
            _change = change;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(Environments.Production);

            var settings = new Dictionary<string, string>
            {
                ["BDAEY_CSRF_KEY"] = CsrfKey,
                ["BDAEY_SECRETS_KEY"] = SecretsKey,
                ["BDAEY_PLATFORM_HOST"] = PlatformHost,
                ["BDAEY_INTERNAL_TOKEN"] = InternalToken,
                ["BDAEY_SEED_DEV"] = "0",
                ["ConnectionStrings:App"] = _fixture.AppConnectionString,
                ["ConnectionStrings:Platform"] = _fixture.PlatformConnectionString,
            };

            _change(settings);

            foreach (var (key, value) in settings)
            {
                builder.UseSetting(key, value);
            }
        }
    }
}
