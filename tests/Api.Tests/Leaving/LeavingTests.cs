using System.Net;
using Bdaey.Api.Identity;
using Bdaey.Api.Tests.Identity;
using Bdaey.Api.Tests.Tenancy;
using Microsoft.AspNetCore.Identity;
using Npgsql;
using Xunit;

namespace Bdaey.Api.Tests.Leaving;

/// <summary>
/// Leaving, from the shop's own side: the file it downloads, the request it records, and the two
/// states in which a shop must still be able to do both.
///
/// The export test seeds a distinct setting on each of the two tenants, because the one thing
/// that must never happen is one shop's file carrying another shop's rows: the assertion is what
/// is absent from the file as much as what is in it.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class LeavingTests : IClassFixture<TenancyApiFactory>
{
    private readonly TenancyFixture _fixture;
    private readonly TenancyApiFactory _factory;

    public LeavingTests(TenancyFixture fixture, TenancyApiFactory factory)
    {
        _fixture = fixture;
        _factory = factory;
    }

    [Fact]
    public async Task The_Download_Carries_Only_That_Shops_Data()
    {
        // Two tenants nobody else's test counts settings on, so this cannot disturb them.
        await SeedSettingAsync(TenancyFixture.TenantSolo, "solo-only", "solo-value");
        await SeedSettingAsync(TenancyFixture.TenantSuspended, "suspended-only", "suspended-value");

        var solo = AuthTestClient.Create(_factory, TenancyFixture.HostSolo);
        Assert.Equal(
            HttpStatusCode.OK,
            (await solo.LoginAsync(TenancyFixture.SoloOwnerEmail, TenancyFixture.Password)).StatusCode);

        var response = await solo.GetAsync("/api/account/export");
        var raw = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"export answered {(int)response.StatusCode}: {raw}");
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.NotNull(response.Content.Headers.ContentDisposition?.FileName);

        var body = await response.Content.ReadAsStringAsync();

        Assert.Contains("solo-value", body, StringComparison.Ordinal);
        Assert.Contains("Solo Co", body, StringComparison.Ordinal);

        // The other shop's setting is not in this file, and neither is its name.
        Assert.DoesNotContain("suspended-value", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Suspended Co", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Asking_To_Leave_Is_Recorded_Once()
    {
        var owner = AuthTestClient.Create(_factory, TenancyFixture.HostSolo);
        Assert.Equal(
            HttpStatusCode.OK,
            (await owner.LoginAsync(TenancyFixture.SoloOwnerEmail, TenancyFixture.Password)).StatusCode);

        var first = await owner.PostJsonAsync("/api/account/deletion-request", new { reason = "بنقفل المحل" });
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var firstId = (await ReadJsonAsync(first)).GetProperty("request").GetProperty("id").GetGuid();

        var second = await owner.PostJsonAsync("/api/account/deletion-request", new { reason = "مرة تانية" });
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var secondId = (await ReadJsonAsync(second)).GetProperty("request").GetProperty("id").GetGuid();

        // One request, not two: the second click answered with the one already there.
        Assert.Equal(firstId, secondId);
        Assert.Equal(1, await PendingCountAsync(TenancyFixture.TenantSolo));

        // And the shop's own screen reads it back.
        var current = await owner.GetAsync("/api/account/deletion-request");
        Assert.Equal(HttpStatusCode.OK, current.StatusCode);
        Assert.Equal(firstId, (await ReadJsonAsync(current)).GetProperty("request").GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task A_Suspended_Shop_Can_Still_Sign_In_And_Ask_To_Leave_And_Nothing_Else()
    {
        await EnsureSuspendedOwnerAsync();

        var shop = AuthTestClient.Create(_factory, TenancyFixture.HostSuspended);
        var login = await shop.LoginAsync("owner@suspended.test", TenancyFixture.Password);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        // Its other pages are still refused: signing in is not being served.
        Assert.Equal(HttpStatusCode.Forbidden, (await shop.GetAsync("/api/tenancy/me")).StatusCode);

        // The two routes it keeps.
        var asked = await shop.PostJsonAsync("/api/account/deletion-request", new { reason = (string?)null });
        Assert.True(
            asked.StatusCode == HttpStatusCode.OK,
            $"the suspended shop's request answered {(int)asked.StatusCode}: {await asked.Content.ReadAsStringAsync()}");
        Assert.Equal(HttpStatusCode.OK, (await shop.GetAsync("/api/account/export")).StatusCode);

        Assert.Equal(1, await PendingCountAsync(TenancyFixture.TenantSuspended));
    }

    [Fact]
    public async Task A_Read_Only_Shop_Can_Still_Ask_To_Leave()
    {
        var solo = TenancyFixture.TenantSolo;
        var was = await StatusAsync(solo);

        try
        {
            await SetStatusAsync(solo, "read_only");

            var shop = AuthTestClient.Create(_factory, TenancyFixture.HostSolo);
            Assert.Equal(
                HttpStatusCode.OK,
                (await shop.LoginAsync(TenancyFixture.SoloOwnerEmail, TenancyFixture.Password)).StatusCode);

            var asked = await shop.PostJsonAsync("/api/account/deletion-request", new { reason = "بنقفل" });
            Assert.True(
                asked.StatusCode == HttpStatusCode.OK,
                $"the read-only shop's request answered {(int)asked.StatusCode}: {await asked.Content.ReadAsStringAsync()}");
            Assert.Equal(HttpStatusCode.OK, (await shop.GetAsync("/api/account/export")).StatusCode);

            // A read still works, and an ordinary write is still refused.
            Assert.Equal(HttpStatusCode.OK, (await shop.GetAsync("/api/account/invoices")).StatusCode);
            Assert.Equal(
                HttpStatusCode.Forbidden,
                (await shop.PostJsonAsync("/api/account/tickets", new { subject = "x", body = "y" })).StatusCode);
        }
        finally
        {
            await SetStatusAsync(solo, was);
        }
    }

    private static async Task<System.Text.Json.JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        using var document = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    private async Task SeedSettingAsync(Guid tenantId, string key, string value)
    {
        await using var connection = new NpgsqlConnection(_fixture.AdminConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            insert into tenant_settings (tenant_id, key, value)
            values (@tenantId, @key, to_jsonb(@value::text))
            on conflict (tenant_id, key) do update set value = excluded.value
            """;
        command.Parameters.AddWithValue("@tenantId", tenantId);
        command.Parameters.AddWithValue("@key", key);
        command.Parameters.AddWithValue("@value", value);
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>
    /// The fixture seeds no user for the suspended shop, because until now nothing could sign in
    /// there. One is added here, with the same password every other seeded user has.
    /// </summary>
    private async Task EnsureSuspendedOwnerAsync()
    {
        var hash = new PasswordHasher<User>().HashPassword(
            new User
            {
                Email = "owner@suspended.test",
                PasswordHash = string.Empty,
                Role = Roles.Owner,
            },
            TenancyFixture.Password);

        await using var connection = new NpgsqlConnection(_fixture.AdminConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            insert into users (tenant_id, email, password_hash, role, display_name)
            values (@tenantId, 'owner@suspended.test', @hash, 'owner', 'Suspended Owner')
            on conflict (tenant_id, email) do update set password_hash = excluded.password_hash
            """;
        command.Parameters.AddWithValue("@tenantId", TenancyFixture.TenantSuspended);
        command.Parameters.AddWithValue("@hash", hash);
        await command.ExecuteNonQueryAsync();
    }

    private async Task<int> PendingCountAsync(Guid tenantId)
    {
        await using var connection = new NpgsqlConnection(_fixture.AdminConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText =
            "select count(*)::int from deletion_requests where subject_tenant_id = @tenantId and status = 'pending'";
        command.Parameters.AddWithValue("@tenantId", tenantId);
        return (int)(await command.ExecuteScalarAsync())!;
    }

    private async Task<string> StatusAsync(Guid tenantId)
    {
        await using var connection = new NpgsqlConnection(_fixture.AdminConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "select status from tenants where id = @tenantId";
        command.Parameters.AddWithValue("@tenantId", tenantId);
        return (string)(await command.ExecuteScalarAsync())!;
    }

    private async Task SetStatusAsync(Guid tenantId, string status)
    {
        await using var connection = new NpgsqlConnection(_fixture.AdminConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "update tenants set status = @status where id = @tenantId";
        command.Parameters.AddWithValue("@status", status);
        command.Parameters.AddWithValue("@tenantId", tenantId);
        await command.ExecuteNonQueryAsync();
    }
}
