using System.Net;
using Bdaey.Api.Identity;
using Bdaey.Api.Tests.Tenancy;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Bdaey.Api.Tests.Identity;

/// <summary>
/// Forwarded headers are trusted only when a proxy is configured, and then only from
/// that proxy. The rate limiter partitions on the client IP, so this is the difference
/// between a limiter that works and one a client can step around by sending its own
/// X-Forwarded-For.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class ForwardedHeadersTests : IClassFixture<TenancyApiFactory>
{
    /// <summary>The address the test server reports as the peer, in both tests.</summary>
    private static readonly IPAddress Peer = IPAddress.Parse("10.0.0.5");

    private readonly TenancyApiFactory _factory;

    public ForwardedHeadersTests(TenancyApiFactory factory) => _factory = factory;

    [Fact]
    public async Task A_Spoofed_Forwarded_For_From_An_Untrusted_Peer_Is_Ignored()
    {
        // No BDAEY_KNOWN_PROXIES: the middleware is not in the pipeline at all.
        using var factory = PeerFactory(knownProxy: null);
        var client = AuthTestClient.Create(factory, TenancyFixture.HostA);

        // Every request claims a different client address. If any of them were
        // believed, each would get its own bucket and none would ever be limited.
        for (var request = 1; request <= 20; request++)
        {
            var response = await client.LoginAsync(
                TenancyFixture.AcmeRateLimitEmail,
                TenancyFixture.WrongPassword,
                forwardedFor: $"198.51.100.{request}");
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        var limited = await client.LoginAsync(
            TenancyFixture.AcmeRateLimitEmail,
            TenancyFixture.WrongPassword,
            forwardedFor: "198.51.100.200");

        // One bucket, because the header was ignored: the real peer is the key.
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
    }

    [Fact]
    public async Task A_Trusted_Proxys_Forwarded_For_Is_Honoured()
    {
        using var factory = PeerFactory(knownProxy: Peer.ToString());
        var client = AuthTestClient.Create(factory, TenancyFixture.HostA);

        for (var request = 1; request <= 20; request++)
        {
            var response = await client.LoginAsync(
                TenancyFixture.AcmeRateLimitEmail,
                TenancyFixture.WrongPassword,
                forwardedFor: "198.51.100.1");
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        var sameClient = await client.LoginAsync(
            TenancyFixture.AcmeRateLimitEmail, TenancyFixture.WrongPassword, forwardedFor: "198.51.100.1");
        Assert.Equal(HttpStatusCode.TooManyRequests, sameClient.StatusCode);

        // A different forwarded client is a different bucket, which is the whole point
        // of believing the header from a proxy: one client cannot exhaust another's.
        var otherClient = await client.LoginAsync(
            TenancyFixture.AcmeRateLimitEmail, TenancyFixture.WrongPassword, forwardedFor: "198.51.100.2");
        Assert.Equal(HttpStatusCode.Unauthorized, otherClient.StatusCode);
    }

    /// <summary>
    /// A factory whose requests arrive from <see cref="Peer"/>, optionally with that
    /// address configured as the trusted proxy.
    /// </summary>
    private WebApplicationFactory<Program> PeerFactory(string? knownProxy) =>
        _factory.WithWebHostBuilder(builder =>
        {
            if (knownProxy is not null)
            {
                builder.UseSetting(TrustedProxies.ConfigurationName, knownProxy);
            }

            builder.ConfigureServices(services =>
                services.AddSingleton<IStartupFilter>(new PeerAddressStartupFilter(Peer)));
        });

    /// <summary>
    /// The test server has no real socket, so the peer address is set here, before the
    /// forwarded-header middleware reads it.
    /// </summary>
    private sealed class PeerAddressStartupFilter(IPAddress peer) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, nextMiddleware) =>
            {
                context.Connection.RemoteIpAddress = peer;
                return nextMiddleware();
            });

            next(app);
        };
    }
}
