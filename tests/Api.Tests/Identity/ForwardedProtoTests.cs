using System.Net;
using System.Net.Http.Json;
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
/// The proxy in front of a production deployment terminates TLS, so the API sees http
/// while the browser sends an https Origin. The forwarded headers are what make those
/// two agree: without them every login behind the proxy is a 403.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class ForwardedProtoTests : IClassFixture<TenancyApiFactory>
{
    /// <summary>The address the test server reports as the peer, in every case here.</summary>
    private static readonly IPAddress Peer = IPAddress.Parse("10.0.0.7");

    private readonly TenancyApiFactory _factory;

    public ForwardedProtoTests(TenancyApiFactory factory) => _factory = factory;

    [Fact]
    public async Task A_Login_Behind_The_Proxy_Is_Accepted_And_The_Same_Request_Without_It_Is_Not()
    {
        // What the proxy sends: http on the wire, https in X-Forwarded-Proto, and an Origin
        // the browser set from the https address bar.
        using var behindProxy = PeerFactory(knownProxy: Peer.ToString());
        var throughProxy = await LoginAsync(behindProxy, forwardedProto: "https", forwardedFor: "198.51.100.21");
        Assert.Equal(HttpStatusCode.OK, throughProxy.StatusCode);

        // The same request from a peer nobody configured as a proxy: the header is ignored,
        // the API sees http where the Origin says https, and the login is refused.
        using var direct = PeerFactory(knownProxy: null);
        var refused = await LoginAsync(direct, forwardedProto: "https", forwardedFor: "198.51.100.22");
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
    }

    private static async Task<HttpResponseMessage> LoginAsync(
        WebApplicationFactory<Program> factory, string forwardedProto, string forwardedFor)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("http://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = false,
        });

        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login");
        request.Headers.Host = TenancyFixture.HostA;
        request.Headers.Add("Origin", $"https://{TenancyFixture.HostA}");
        request.Headers.Add("X-Forwarded-Proto", forwardedProto);
        request.Headers.Add("X-Forwarded-For", forwardedFor);
        request.Content = JsonContent.Create(new
        {
            email = TenancyFixture.AcmeOwnerEmail,
            password = TenancyFixture.Password,
        });

        return await client.SendAsync(request);
    }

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
