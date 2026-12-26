using System.Net.Http.Json;
using System.Text.Json;
using Bdaey.Api.Identity;
using Bdaey.Api.Tests.Tenancy;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Bdaey.Api.Tests.Identity;

/// <summary>
/// A client for one tenant host that carries the session cookie and the CSRF token
/// explicitly, so a test can replay, drop or replace either one.
///
/// The base address is https on purpose: the session cookie is __Host- and Secure,
/// and Secure is never relaxed for tests, so the tests use the scheme a browser would.
/// Cookies are not handled by the container either: the test decides exactly which
/// cookie goes on which request, which is what the cross-host test needs.
/// </summary>
internal sealed class AuthTestClient
{
    private readonly HttpClient _http;

    private AuthTestClient(HttpClient http, string host)
    {
        _http = http;
        Host = host;
    }

    public string Host { get; }

    /// <summary>The full name=value pair, or null when there is no session.</summary>
    public string? Cookie { get; private set; }

    public string? CsrfToken { get; private set; }

    public static AuthTestClient Create(TenancyApiFactory factory, string host)
    {
        var http = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = false,
        });

        return new AuthTestClient(http, host);
    }

    /// <summary>Presents a session token a test minted, instead of one login returned.</summary>
    public void UseSessionToken(string sessionToken)
    {
        Cookie = $"{SessionCookie.Name}={sessionToken}";
        CsrfToken = null;
    }

    public async Task<HttpResponseMessage> LoginAsync(string email, string password, string? origin = null)
    {
        var request = NewRequest(HttpMethod.Post, "/api/auth/login");
        request.Headers.Add("Origin", origin ?? $"https://{Host}");
        request.Content = JsonContent.Create(new { email, password });

        var response = await _http.SendAsync(request);
        await CaptureAsync(response);
        return response;
    }

    public Task<HttpResponseMessage> GetAsync(string path, string? host = null) =>
        _http.SendAsync(NewRequest(HttpMethod.Get, path, host));

    public async Task<HttpResponseMessage> PostJsonAsync(
        string path,
        object? body = null,
        bool withCsrf = true,
        string? origin = null,
        string? host = null)
    {
        var request = NewRequest(HttpMethod.Post, path, host);

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        if (withCsrf && CsrfToken is not null)
        {
            request.Headers.Add(CsrfProtectionMiddleware.HeaderName, CsrfToken);
        }

        if (origin is not null)
        {
            request.Headers.Add("Origin", origin);
        }

        return await _http.SendAsync(request);
    }

    /// <summary>A form-encoded login: what a cross-site HTML form would send.</summary>
    public Task<HttpResponseMessage> PostFormAsync(string path, string body)
    {
        var request = NewRequest(HttpMethod.Post, path);
        request.Content = new StringContent(
            body, System.Text.Encoding.UTF8, "application/x-www-form-urlencoded");
        return _http.SendAsync(request);
    }

    private HttpRequestMessage NewRequest(HttpMethod method, string path, string? host = null)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Host = host ?? Host;

        if (Cookie is not null)
        {
            request.Headers.Add("Cookie", Cookie);
        }

        return request;
    }

    /// <summary>Keeps the session from a successful login: the cookie and the CSRF token.</summary>
    private async Task CaptureAsync(HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode)
        {
            return;
        }

        if (response.Headers.TryGetValues("Set-Cookie", out var cookies))
        {
            foreach (var cookie in cookies)
            {
                if (cookie.StartsWith(SessionCookie.Name + "=", StringComparison.Ordinal))
                {
                    Cookie = cookie.Split(';', 2)[0];
                }
            }
        }

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        if (body.RootElement.TryGetProperty("csrfToken", out var csrf))
        {
            CsrfToken = csrf.GetString();
        }
    }
}
