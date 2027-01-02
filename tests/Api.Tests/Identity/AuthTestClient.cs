using System.Net.Http.Json;
using System.Text.Json;
using Bdaey.Api.Identity;
using Bdaey.Api.Tenancy;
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
public sealed class AuthTestClient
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

    public static AuthTestClient Create(WebApplicationFactory<Program> factory, string host)
    {
        var http = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = false,
        });

        // The API refuses anything without the shared token (InternalOnlyMiddleware). The
        // factory's own ConfigureClient adds it, but not every test builds its client from
        // that factory, so it is added here too.
        http.DefaultRequestHeaders.Remove(InternalOnlyMiddleware.HeaderName);
        http.DefaultRequestHeaders.Add(
            InternalOnlyMiddleware.HeaderName, InternalTenantHeader.DevelopmentDefault);

        return new AuthTestClient(http, host);
    }

    /// <summary>Presents a session token a test minted, instead of one login returned.</summary>
    public void UseSessionToken(string sessionToken) => UseCookie($"{SessionCookie.Name}={sessionToken}");

    /// <summary>Presents a cookie exactly as it was received, and drops the CSRF token.</summary>
    public void UseCookie(string cookie)
    {
        Cookie = cookie;
        CsrfToken = null;
    }

    public async Task<HttpResponseMessage> LoginAsync(
        string email,
        string password,
        string? origin = null,
        string? forwardedFor = null)
    {
        var request = NewRequest(HttpMethod.Post, "/api/auth/login");
        request.Headers.Add("Origin", origin ?? $"https://{Host}");
        request.Content = JsonContent.Create(new { email, password });

        if (forwardedFor is not null)
        {
            request.Headers.Add("X-Forwarded-For", forwardedFor);
        }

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
        string? host = null,
        string? idempotencyKey = null)
    {
        var request = NewRequest(HttpMethod.Post, path, host);

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        if (idempotencyKey is not null)
        {
            request.Headers.Add("Idempotency-Key", idempotencyKey);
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

    /// <summary>A JSON PUT carrying the CSRF token, the way settings are replaced.</summary>
    public async Task<HttpResponseMessage> PutJsonAsync(
        string path,
        object? body = null,
        bool withCsrf = true,
        string? origin = null,
        string? host = null)
    {
        var request = NewRequest(HttpMethod.Put, path, host);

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

    /// <summary>A DELETE carrying the CSRF token, the way the session list ends a session.</summary>
    public async Task<HttpResponseMessage> DeleteAsync(
        string path,
        bool withCsrf = true,
        string? host = null)
    {
        var request = NewRequest(HttpMethod.Delete, path, host);

        if (withCsrf && CsrfToken is not null)
        {
            request.Headers.Add(CsrfProtectionMiddleware.HeaderName, CsrfToken);
        }

        return await _http.SendAsync(request);
    }

    /// <summary>A JSON PATCH carrying the CSRF token, the way the dashboard edits a user.</summary>
    public async Task<HttpResponseMessage> PatchJsonAsync(
        string path,
        object? body = null,
        bool withCsrf = true,
        string? origin = null,
        string? host = null)
    {
        var request = NewRequest(HttpMethod.Patch, path, host);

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

    /// <summary>
    /// A JSON login whose length the client never declares (chunked), so the server
    /// cannot take the size from Content-Length.
    /// </summary>
    public Task<HttpResponseMessage> PostUndeclaredLengthJsonAsync(string path, string json)
    {
        var request = NewRequest(HttpMethod.Post, path);
        request.Content = new UndeclaredLengthJsonContent(json);
        return _http.SendAsync(request);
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

    /// <summary>JSON content that never declares a length, so the request is chunked.</summary>
    private sealed class UndeclaredLengthJsonContent : HttpContent
    {
        private readonly byte[] _body;

        public UndeclaredLengthJsonContent(string json)
        {
            _body = System.Text.Encoding.UTF8.GetBytes(json);
            Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
        }

        protected override Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context) =>
            stream.WriteAsync(_body).AsTask();

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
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
