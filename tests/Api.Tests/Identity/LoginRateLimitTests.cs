using System.Net;
using Bdaey.Api.Tests.Tenancy;
using Xunit;

namespace Bdaey.Api.Tests.Identity;

/// <summary>
/// The login rate limiter: a fixed window of 20 requests per 5 minutes, per host and
/// client IP, applied before any user lookup. It has its own factory because the
/// limiter's state is per application instance.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class LoginRateLimitTests : IClassFixture<TenancyApiFactory>
{
    private readonly TenancyApiFactory _factory;

    public LoginRateLimitTests(TenancyApiFactory factory) => _factory = factory;

    [Fact]
    public async Task The_Twenty_First_Login_Request_In_The_Window_Is_A_429()
    {
        var client = AuthTestClient.Create(_factory, TenancyFixture.HostA);

        for (var request = 1; request <= 20; request++)
        {
            var response = await client.LoginAsync(
                TenancyFixture.AcmeRateLimitEmail, TenancyFixture.WrongPassword);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        // The correct password on the 21st request is still refused: the limiter runs
        // before the tenant transaction and before any user lookup.
        var limited = await client.LoginAsync(TenancyFixture.AcmeRateLimitEmail, TenancyFixture.Password);

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Empty(await limited.Content.ReadAsByteArrayAsync());
        Assert.False(limited.Headers.Contains("Set-Cookie"));
    }
}
