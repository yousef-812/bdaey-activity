using System.Net.Http.Json;
using System.Text.Json;
using Bdaey.Api.Platform;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Bdaey.Api.Tests.Platform;

/// <summary>
/// A client for the platform host that carries the administrator cookie and the CSRF
/// token explicitly, so a test can replay, drop or replace either one. The tenant client
/// (<c>AuthTestClient</c>) is deliberately separate: the two cookies and the two CSRF
/// derivations must not be interchangeable, and a shared client would hide that.
/// </summary>
internal sealed class PlatformTestClient
{
    /// <summary>The platform host the test factory configures.</summary>
    public const string Host = "admin.localhost";

    private readonly HttpClient _http;

    private PlatformTestClient(HttpClient http) => _http = http;

    public string? Cookie { get; private set; }

    public string? CsrfToken { get; private set; }

    public static PlatformTestClient Create(WebApplicationFactory<Program> factory)
    {
        var http = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = false,
        });

        return new PlatformTestClient(http);
    }

    public void UseCookie(string? cookie)
    {
        Cookie = cookie;
        CsrfToken = null;
    }

    public void UseSession(string cookie, string csrfToken)
    {
        Cookie = cookie;
        CsrfToken = csrfToken;
    }

    public async Task<HttpResponseMessage> LoginAsync(string email, string password)
    {
        var response = await PostJsonAsync(
            PlatformEndpoints.LoginPath, new { email, password }, withCsrf: false, allowAnonymous: true);
        await CaptureAsync(response);
        return response;
    }

    public Task<HttpResponseMessage> GetAsync(string path, string? host = null) =>
        _http.SendAsync(NewRequest(HttpMethod.Get, path, host));

    public async Task<HttpResponseMessage> PostJsonAsync(
        string path,
        object? body = null,
        bool withCsrf = true,
        string? host = null,
        bool allowAnonymous = false)
    {
        var request = NewRequest(HttpMethod.Post, path, host);
        request.Content = JsonContent.Create(body ?? new { });

        if (withCsrf && !allowAnonymous && CsrfToken is not null)
        {
            request.Headers.Add("X-CSRF-Token", CsrfToken);
        }

        return await _http.SendAsync(request);
    }

    public async Task<HttpResponseMessage> DeleteAsync(string path, bool withCsrf = true, string? host = null)
    {
        var request = NewRequest(HttpMethod.Delete, path, host);
        if (withCsrf && CsrfToken is not null)
        {
            request.Headers.Add("X-CSRF-Token", CsrfToken);
        }

        return await _http.SendAsync(request);
    }

    public async Task<HttpResponseMessage> PutJsonAsync(string path, object? body = null, bool withCsrf = true)
    {
        var request = NewRequest(HttpMethod.Put, path);
        request.Content = JsonContent.Create(body ?? new { });
        if (withCsrf && CsrfToken is not null)
        {
            request.Headers.Add("X-CSRF-Token", CsrfToken);
        }

        return await _http.SendAsync(request);
    }

    public async Task<HttpResponseMessage> PatchJsonAsync(string path, object? body = null, bool withCsrf = true)
    {
        var request = NewRequest(HttpMethod.Patch, path);
        request.Content = JsonContent.Create(body ?? new { });
        if (withCsrf && CsrfToken is not null)
        {
            request.Headers.Add("X-CSRF-Token", CsrfToken);
        }

        return await _http.SendAsync(request);
    }

    /// <summary>Reads a JSON property out of a response body.</summary>
    public static async Task<JsonElement> BodyAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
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

    /// <summary>
    /// Keeps the session from a successful response: the cookie and the CSRF token.
    /// Public because a rotation (the second factor, a re-login) hands over a new one.
    /// </summary>
    public async Task CaptureAsync(HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode)
        {
            return;
        }

        if (response.Headers.TryGetValues("Set-Cookie", out var cookies))
        {
            foreach (var cookie in cookies)
            {
                if (cookie.StartsWith(PlatformSessionCookie.Name + "=", StringComparison.Ordinal))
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
