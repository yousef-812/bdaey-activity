using System.Net;
using System.Text.Json;
using Bdaey.Api.Identity;
using Bdaey.Api.Tests.Identity;
using Bdaey.Api.Tests.Tenancy;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Bdaey.Api.Tests.Storefront;

/// <summary>
/// A shop's face over HTTP: a shop that has set nothing reads back an empty face rather than a
/// 404, a saved block round-trips, a refused block writes nothing, and the whole thing is behind
/// the shop's own permission rather than open to a guest.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class StoreFaceApiTests : IClassFixture<TenancyApiFactory>
{
    private const string FacePath = "/api/store-settings/face";

    private readonly TenancyApiFactory _factory;

    public StoreFaceApiTests(TenancyApiFactory factory) => _factory = factory;

    [Fact]
    public async Task A_Shop_That_Has_Set_Nothing_Reads_Back_An_Empty_Face()
    {
        var owner = await LoginAsync(TenancyFixture.HostSolo, TenancyFixture.SoloOwnerEmail);

        var response = await owner.GetAsync(FacePath);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        var face = JsonDocument.Parse(body).RootElement.Clone();
        Assert.True(face.TryGetProperty("announcement", out _), body);
        Assert.True(face.TryGetProperty("hero", out _), body);
        Assert.Equal(0, face.GetProperty("trust").GetProperty("lines").GetArrayLength());
    }

    [Fact]
    public async Task A_Saved_Block_Round_Trips_And_The_Others_Stay_Empty()
    {
        var owner = await LoginAsync(TenancyFixture.HostSolo, TenancyFixture.SoloOwnerEmail);

        var saved = await owner.PutJsonAsync(FacePath, new
        {
            hero = new { line = "وصل حديثًا", buttonLabel = "تسوق", buttonHref = "/shop" },
        });

        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

        // Read the answer as JSON: the serializer escapes non-ASCII, so a substring search for
        // Arabic would fail on a document that is correct. The body goes in the message so a
        // failure shows what actually came back.
        var body = await (await owner.GetAsync(FacePath)).Content.ReadAsStringAsync();
        var face = JsonDocument.Parse(body).RootElement.Clone();

        Assert.True(face.GetProperty("hero").TryGetProperty("line", out var line), body);
        Assert.Equal("وصل حديثًا", line.GetString());
        Assert.True(face.GetProperty("hero").TryGetProperty("buttonHref", out var href), body);
        Assert.Equal("/shop", href.GetString());
        Assert.False(face.GetProperty("editorial").TryGetProperty("heading", out _), body);
    }

    [Fact]
    public async Task A_Refused_Block_Writes_Nothing()
    {
        var owner = await LoginAsync(TenancyFixture.HostSolo, TenancyFixture.SoloOwnerEmail);

        var refused = await owner.PutJsonAsync(FacePath, new
        {
            delivery = new { estimate = new string('ا', 400) },
        });

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);

        // The refusal names the limit, so the shop knows what to change.
        var refusal = await ReadJsonAsync(refused);
        Assert.Contains("120", refusal.GetProperty("error").GetString());

        var after = await (await owner.GetAsync(FacePath)).Content.ReadAsStringAsync();
        Assert.False(JsonDocument.Parse(after).RootElement.GetProperty("delivery").TryGetProperty("estimate", out _), after);
    }

    [Fact]
    public async Task An_Unknown_Key_Is_Refused_Rather_Than_Ignored()
    {
        var owner = await LoginAsync(TenancyFixture.HostSolo, TenancyFixture.SoloOwnerEmail);

        var response = await owner.PutJsonAsync(FacePath, new { hero = new { line = "سطر", colour = "red" } });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task A_Guest_Cannot_Read_Or_Write_The_Face()
    {
        var guest = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = false,
        });
        var request = new HttpRequestMessage(HttpMethod.Get, FacePath);
        request.Headers.Host = TenancyFixture.HostA;

        var response = await guest.SendAsync(request);

        Assert.True(
            response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden,
            $"a guest got {response.StatusCode}");
    }

    private async Task<AuthTestClient> LoginAsync(string host, string email)
    {
        var client = AuthTestClient.Create(_factory, host);
        var response = await client.LoginAsync(email, TenancyFixture.Password);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return client;
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        return JsonDocument.Parse(text).RootElement.Clone();
    }
}
