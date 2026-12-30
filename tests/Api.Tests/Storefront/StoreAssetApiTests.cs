using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Bdaey.Api.Identity;
using Bdaey.Api.Tests.Identity;
using Bdaey.Api.Tests.Tenancy;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Bdaey.Api.Tests.Storefront;

/// <summary>
/// The shop's own pictures over HTTP: an upload answers with a key and a URL, the URL serves the
/// bytes that went in, a file that is not an image is refused, and a caller without the shop's
/// permission cannot upload at all.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class StoreAssetApiTests : IClassFixture<TenancyApiFactory>
{
    private const string UploadPath = "/api/store-settings/face/images";

    // A 1x1 PNG. The bytes decide what the file is, so a real header is the whole test.
    private static readonly byte[] OnePixelPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8DwHwAFAAH/q842iQAAAABJRU5ErkJggg==");

    private readonly TenancyApiFactory _factory;

    public StoreAssetApiTests(TenancyApiFactory factory) => _factory = factory;

    [Fact]
    public async Task An_Upload_Answers_With_A_Key_And_The_Url_Serves_The_Same_Bytes()
    {
        var owner = await LoginAsync();

        var uploaded = await UploadAsync(owner, OnePixelPng, "hero.png", "image/png");

        Assert.Equal(HttpStatusCode.Created, uploaded.StatusCode);
        var body = await uploaded.Content.ReadAsStringAsync();
        var asset = JsonDocument.Parse(body).RootElement.Clone();
        var key = asset.GetProperty("imageKey").GetString();
        var url = asset.GetProperty("imageUrl").GetString();
        Assert.False(string.IsNullOrWhiteSpace(key), body);
        Assert.Equal(1, asset.GetProperty("width").GetInt32());
        Assert.Equal(1, asset.GetProperty("height").GetInt32());
        Assert.Equal($"/images/{key}", url);

        // The picture comes back from the URL the face will store, byte for byte.
        var served = await _factory.CreateClient().GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, served.StatusCode);
        Assert.Equal(OnePixelPng, await served.Content.ReadAsByteArrayAsync());
        Assert.Equal("image/png", served.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task A_File_That_Is_Not_An_Image_Is_Refused()
    {
        var owner = await LoginAsync();

        var refused = await UploadAsync(owner, Encoding.UTF8.GetBytes("#!/bin/sh\necho hi\n"), "hero.png",
            "image/png");

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        var body = await refused.Content.ReadAsStringAsync();
        Assert.Contains("JPEG", body);
    }

    [Fact]
    public async Task An_Empty_File_Is_Refused()
    {
        var owner = await LoginAsync();

        var refused = await UploadAsync(owner, [], "hero.png", "image/png");

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
    }

    [Fact]
    public async Task A_Guest_Cannot_Upload()
    {
        var guest = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = false,
        });
        var request = new HttpRequestMessage(HttpMethod.Post, UploadPath);
        request.Headers.Host = TenancyFixture.HostSolo;
        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(OnePixelPng), "file", "hero.png");
        request.Content = form;

        var refused = await guest.SendAsync(request);

        Assert.True(
            refused.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden,
            $"a guest got {refused.StatusCode}");
    }

    /// <summary>
    /// A multipart POST carrying the session cookie and the CSRF token the login returned. The
    /// shared test client speaks JSON, and the upload is the one surface that takes a file.
    /// </summary>
    private async Task<HttpResponseMessage> UploadAsync(
        AuthTestClient owner,
        byte[] content,
        string fileName,
        string contentType)
    {
        var http = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = false,
        });

        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(file, "file", fileName);

        var request = new HttpRequestMessage(HttpMethod.Post, UploadPath)
        {
            Content = form,
        };
        request.Headers.Host = owner.Host;
        request.Headers.Add("Cookie", owner.Cookie);
        request.Headers.Add(CsrfProtectionMiddleware.HeaderName, owner.CsrfToken);
        request.Headers.Add("Origin", $"https://{owner.Host}");
        return await http.SendAsync(request);
    }

    private async Task<AuthTestClient> LoginAsync()
    {
        var client = AuthTestClient.Create(_factory, TenancyFixture.HostSolo);
        var response = await client.LoginAsync(TenancyFixture.SoloOwnerEmail, TenancyFixture.Password);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return client;
    }
}
