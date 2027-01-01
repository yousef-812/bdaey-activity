using System.Net;
using System.Text.Json;
using Bdaey.Api.Tests.Identity;
using Bdaey.Api.Tests.Tenancy;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Bdaey.Api.Tests.Storefront;

/// <summary>
/// The staff-side delivery zone list. The guest list carries only the zones a customer may order
/// to, so an owner who switched a governorate off used to lose it: it vanished from the only list
/// there was. These tests pin the two reads apart - the guest list stays active-only, the staff
/// list carries the switched-off ones with their id - and pin the delete, which is the only way to
/// get rid of a zone the shop no longer delivers to at all.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class StoreZoneStaffApiTests : IClassFixture<TenancyApiFactory>
{
    private const string GuestPath = "/api/store/zones";

    private const string StaffPath = "/api/store-settings/zones";

    private readonly TenancyApiFactory _factory;

    public StoreZoneStaffApiTests(TenancyApiFactory factory) => _factory = factory;

    [Fact]
    public async Task A_Switched_Off_Zone_Leaves_The_Guest_List_And_Stays_In_The_Staff_List()
    {
        var owner = await LoginAsync(TenancyFixture.HostSolo, TenancyFixture.SoloOwnerEmail);

        var saved = await owner.PutJsonAsync(StaffPath, new
        {
            governorate = "Giza-Staff-Read",
            fee = 25,
            isActive = false,
        });
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

        // The customer's list does not carry it: a switched-off zone is not deliverable.
        var guest = await ReadJsonAsync(await GuestGetAsync(GuestPath));
        Assert.DoesNotContain("Giza-Staff-Read", Governorates(guest));

        // The staff list does, with its id and its state, so the owner can see and undo it.
        var staff = await ReadJsonAsync(await owner.GetAsync(StaffPath));
        var zone = FindZone(staff, "Giza-Staff-Read");
        Assert.False(zone.GetProperty("isActive").GetBoolean());
        Assert.Equal(25m, zone.GetProperty("fee").GetDecimal());
        Assert.NotEqual(Guid.Empty, zone.GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task A_Deleted_Zone_Is_Gone_From_Both_Lists()
    {
        var owner = await LoginAsync(TenancyFixture.HostSolo, TenancyFixture.SoloOwnerEmail);

        var saved = await owner.PutJsonAsync(StaffPath, new
        {
            governorate = "Fayoum-Staff-Delete",
            fee = 30,
            isActive = true,
        });
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

        var before = await ReadJsonAsync(await owner.GetAsync(StaffPath));
        var id = FindZone(before, "Fayoum-Staff-Delete").GetProperty("id").GetGuid();

        var deleted = await owner.DeleteAsync($"{StaffPath}/{id}");
        Assert.True(deleted.StatusCode == HttpStatusCode.OK, await deleted.Content.ReadAsStringAsync());

        var after = await ReadJsonAsync(await owner.GetAsync(StaffPath));
        Assert.DoesNotContain("Fayoum-Staff-Delete", Governorates(after));

        var guest = await ReadJsonAsync(await GuestGetAsync(GuestPath));
        Assert.DoesNotContain("Fayoum-Staff-Delete", Governorates(guest));
    }

    [Fact]
    public async Task Deleting_A_Zone_That_Is_Not_There_Is_A_404()
    {
        var owner = await LoginAsync(TenancyFixture.HostSolo, TenancyFixture.SoloOwnerEmail);

        var response = await owner.DeleteAsync($"{StaffPath}/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task A_Guest_Cannot_Read_The_Staff_Zone_List()
    {
        var guest = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = false,
        });

        var request = new HttpRequestMessage(HttpMethod.Get, StaffPath);
        request.Headers.Host = TenancyFixture.HostA;

        var response = await guest.SendAsync(request);

        Assert.True(
            response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden,
            $"a guest got {response.StatusCode}");
    }

    private async Task<HttpResponseMessage> GuestGetAsync(string path)
    {
        var guest = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = false,
        });

        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Host = TenancyFixture.HostSolo;
        return await guest.SendAsync(request);
    }

    private static IEnumerable<string?> Governorates(JsonElement zones) =>
        zones.EnumerateArray().Select(zone => zone.GetProperty("governorate").GetString());

    private static JsonElement FindZone(JsonElement zones, string governorate) =>
        zones.EnumerateArray().Single(zone => zone.GetProperty("governorate").GetString() == governorate);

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
        Assert.True(response.IsSuccessStatusCode, text);
        return JsonDocument.Parse(text).RootElement.Clone();
    }
}
