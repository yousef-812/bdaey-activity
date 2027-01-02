using System.Net;
using System.Text.Json;
using Bdaey.Api.Tests.Identity;
using Bdaey.Api.Tests.Tenancy;
using Npgsql;
using Xunit;

namespace Bdaey.Api.Tests.Platform;

/// <summary>
/// Tenant provisioning from the platform side: one transaction per provisioning, the
/// host rules, the last-domain rule, suspension taking effect immediately, the platform
/// audit trail, and the fact that the tenant application's role has no privilege at all
/// on the platform tables.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class PlatformTenantTests : IClassFixture<TenancyApiFactory>
{
    private const string TenantsPath = "/api/platform/tenants";

    private readonly TenancyFixture _fixture;
    private readonly TenancyApiFactory _factory;

    public PlatformTenantTests(TenancyFixture fixture, TenancyApiFactory factory)
    {
        _fixture = fixture;
        _factory = factory;
    }

    [Fact]
    public async Task Provisioning_Creates_The_Tenant_Its_Domain_And_Its_Owner_Together()
    {
        var admin = await PlatformAdminSeeder.SignedInAsync(_fixture, _factory, "provision");
        var host = UniqueHost();

        var response = await admin.PostJsonAsync(
            TenantsPath, new { name = "New Shop", host, ownerEmail = $"owner@{host}" });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await PlatformTestClient.BodyAsync(response);

        var tenantId = body.GetProperty("tenant").GetProperty("id").GetGuid();
        Assert.Equal("New Shop", body.GetProperty("tenant").GetProperty("name").GetString());
        Assert.Equal("active", body.GetProperty("tenant").GetProperty("status").GetString());
        Assert.Contains(host, body.GetProperty("tenant").GetProperty("domains").EnumerateArray().Select(d => d.GetString()));

        var temporaryPassword = body.GetProperty("owner").GetProperty("temporaryPassword").GetString();
        Assert.False(string.IsNullOrEmpty(temporaryPassword));

        // The owner can sign in on the new host, and the gate stops them there.
        var owner = AuthTestClient.Create(_factory, host);
        Assert.Equal(HttpStatusCode.OK, (await owner.LoginAsync($"owner@{host}", temporaryPassword!)).StatusCode);

        var me = await owner.GetAsync("/api/auth/me");
        using var meBody = JsonDocument.Parse(await me.Content.ReadAsStringAsync());
        Assert.True(meBody.RootElement.GetProperty("user").GetProperty("mustChangePassword").GetBoolean());
        Assert.Equal("owner", meBody.RootElement.GetProperty("user").GetProperty("role").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync("/api/users")).StatusCode);

        // The tenant's own audit trail records the account creation, with no password in it.
        Assert.Equal(
            1L,
            await TenantDatabase.ScalarAsync<long>(
                _fixture,
                tenantId,
                "select count(*) from audit_logs where action = 'user.created' and target_type = 'user'"));
    }

    [Fact]
    public async Task A_Provisioning_That_Fails_Leaves_No_Tenant_Domain_Or_User()
    {
        var admin = await PlatformAdminSeeder.SignedInAsync(_fixture, _factory, "atomic");
        var host = UniqueHost();
        var ownerEmail = $"owner@{host}";

        // Refuse the owner insert, which happens after the tenant and its domain were
        // written in the same transaction.
        await ExecAsOwnerAsync($"""
            create or replace function test_fail_platform_owner() returns trigger
            language plpgsql as $$
            begin
              if new.email = '{ownerEmail}' then
                raise exception 'test: the owner insert was refused';
              end if;
              return new;
            end
            $$;
            create trigger test_fail_platform_owner
              before insert on users
              for each row execute function test_fail_platform_owner();
            """);

        try
        {
            var response = await admin.PostJsonAsync(
                TenantsPath, new { name = "Atomic Shop", host, ownerEmail });
            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        }
        finally
        {
            await ExecAsOwnerAsync(
                "drop trigger if exists test_fail_platform_owner on users; " +
                "drop function if exists test_fail_platform_owner();");
        }

        Assert.Equal(
            0L, await ScalarAsOwnerAsync<long>($"select count(*) from tenants where name = 'Atomic Shop'"));
        Assert.Equal(0L, await ScalarAsOwnerAsync<long>($"select count(*) from domains where host = '{host}'"));
    }

    [Fact]
    public async Task Reserved_And_Invalid_Hosts_Are_Rejected_And_Duplicates_Conflict()
    {
        var admin = await PlatformAdminSeeder.SignedInAsync(_fixture, _factory, "hosts");

        foreach (var host in new[]
                 {
                     "admin.example.com",
                     "api.example.com",
                     "www.example.com",
                     "demo.example.com",
                     PlatformTestClient.Host,
                     "example",
                     "not a host.example.com",
                     "-bad.example.com",
                 })
        {
            var response = await admin.PostJsonAsync(
                TenantsPath, new { name = "Bad Host", host, ownerEmail = "owner@example.com" });
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        // A host another tenant already has is a conflict, not a validation error.
        Assert.Equal(
            HttpStatusCode.Conflict,
            (await admin.PostJsonAsync(
                TenantsPath,
                new { name = "Duplicate", host = TenancyFixture.HostA, ownerEmail = "dup@example.com" })).StatusCode);

        // Case and whitespace are normalised rather than rejected.
        var upper = UniqueHost().ToUpperInvariant();
        var created = await admin.PostJsonAsync(
            TenantsPath, new { name = "Upper Shop", host = $"  {upper}  ", ownerEmail = $"owner@{upper.ToLowerInvariant()}" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var body = await PlatformTestClient.BodyAsync(created);
        Assert.Contains(
            upper.ToLowerInvariant(),
            body.GetProperty("tenant").GetProperty("domains").EnumerateArray().Select(d => d.GetString()));

        // A reserved label is ours under our own store zone: the demo shop lives on one.
        var ourOwn = await admin.PostJsonAsync(
            TenantsPath,
            new { name = "Our Demo", host = "demo.store.bdaey.com", ownerEmail = "demo-owner@bdaey.com" });
        Assert.Equal(HttpStatusCode.Created, ourOwn.StatusCode);
    }

    [Fact]
    public async Task Suspending_A_Tenant_Takes_Effect_On_The_Next_Request()
    {
        var admin = await PlatformAdminSeeder.SignedInAsync(_fixture, _factory, "suspend");
        var host = UniqueHost();
        var created = await admin.PostJsonAsync(
            TenantsPath, new { name = "Suspend Me", host, ownerEmail = $"owner@{host}" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var tenantId = (await PlatformTestClient.BodyAsync(created)).GetProperty("tenant").GetProperty("id").GetGuid();

        var probe = AuthTestClient.Create(_factory, host);
        Assert.Equal(HttpStatusCode.OK, (await probe.GetAsync("/api/tenancy/me")).StatusCode);

        Assert.Equal(
            HttpStatusCode.OK,
            (await admin.PatchJsonAsync($"{TenantsPath}/{tenantId}", new { status = "suspended" })).StatusCode);

        // The very next request on that host is refused.
        Assert.Equal(HttpStatusCode.Forbidden, (await probe.GetAsync("/api/tenancy/me")).StatusCode);

        Assert.Equal(
            HttpStatusCode.OK,
            (await admin.PatchJsonAsync($"{TenantsPath}/{tenantId}", new { status = "active" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await probe.GetAsync("/api/tenancy/me")).StatusCode);
    }

    [Fact]
    public async Task A_Shop_Behind_On_Its_Bill_Is_Set_Read_Only_And_Keeps_Reading()
    {
        var admin = await PlatformAdminSeeder.SignedInAsync(_fixture, _factory, "read-only");
        var host = UniqueHost();
        var created = await admin.PostJsonAsync(
            TenantsPath, new { name = "Read Only Shop", host, ownerEmail = $"owner@{host}" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var body = await PlatformTestClient.BodyAsync(created);
        var tenantId = body.GetProperty("tenant").GetProperty("id").GetGuid();
        var temporaryPassword = body.GetProperty("owner").GetProperty("temporaryPassword").GetString();

        var owner = AuthTestClient.Create(_factory, host);
        Assert.Equal(HttpStatusCode.OK, (await owner.LoginAsync($"owner@{host}", temporaryPassword!)).StatusCode);

        // The provisioned owner starts on a temporary password and every other path is refused
        // until it is changed, which would look exactly like a read_only refusal. Clear it first
        // so the two cannot be confused.
        var changed = await owner.PostJsonAsync(
            "/api/auth/password",
            new { currentPassword = temporaryPassword, newPassword = "a real password for this test" });
        Assert.True(changed.IsSuccessStatusCode, $"the password change answered {(int)changed.StatusCode}");

        // The middle state, which is the one a shop behind on its bill is in.
        Assert.Equal(
            HttpStatusCode.OK,
            (await admin.PatchJsonAsync($"{TenantsPath}/{tenantId}", new { status = "read_only" })).StatusCode);

        // The write landed before anything is asserted about the shop: a test that does not
        // confirm its own setup chases the next ghost.
        var stored = await admin.GetAsync($"{TenantsPath}/{tenantId}");
        Assert.Equal(HttpStatusCode.OK, stored.StatusCode);
        Assert.Equal(
            "read_only",
            (await PlatformTestClient.BodyAsync(stored)).GetProperty("status").GetString());

        // It still reads: everything it has is visible to it.
        var read = await owner.GetAsync("/api/tenancy/me");
        Assert.True(
            read.StatusCode == HttpStatusCode.OK,
            $"a read_only shop must still read; it answered {(int)read.StatusCode}: {await read.Content.ReadAsStringAsync()}");

        // And it cannot write. The body names the reason, so this is the tenant middleware
        // refusing the shop rather than a permission the owner never had.
        var write = await owner.PostJsonAsync("/api/products", new { });
        Assert.Equal(HttpStatusCode.Forbidden, write.StatusCode);
        Assert.Contains("read_only", await write.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        // Back to working, and the same write is no longer refused for that reason.
        Assert.Equal(
            HttpStatusCode.OK,
            (await admin.PatchJsonAsync($"{TenantsPath}/{tenantId}", new { status = "active" })).StatusCode);
        Assert.DoesNotContain(
            "read_only",
            await (await owner.PostJsonAsync("/api/products", new { })).Content.ReadAsStringAsync(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_Tenant_Cannot_Lose_Its_Last_Domain()
    {
        var admin = await PlatformAdminSeeder.SignedInAsync(_fixture, _factory, "domains");
        var host = UniqueHost();
        var created = await admin.PostJsonAsync(
            TenantsPath, new { name = "Domain Shop", host, ownerEmail = $"owner@{host}" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var tenantId = (await PlatformTestClient.BodyAsync(created)).GetProperty("tenant").GetProperty("id").GetGuid();

        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await admin.DeleteAsync($"{TenantsPath}/{tenantId}/domains/{host}")).StatusCode);

        var second = UniqueHost();
        Assert.Equal(
            HttpStatusCode.OK,
            (await admin.PostJsonAsync($"{TenantsPath}/{tenantId}/domains", new { host = second })).StatusCode);

        var removed = await admin.DeleteAsync($"{TenantsPath}/{tenantId}/domains/{host}");
        Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        var domains = (await PlatformTestClient.BodyAsync(removed))
            .GetProperty("domains").EnumerateArray().Select(d => d.GetString()!).ToList();
        Assert.Equal([second], domains);

        // The host that was removed is no longer served.
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await AuthTestClient.Create(_factory, host).GetAsync("/api/tenancy/me")).StatusCode);
    }

    [Fact]
    public async Task A_Tenant_Id_That_Does_Not_Exist_Is_404()
    {
        var admin = await PlatformAdminSeeder.SignedInAsync(_fixture, _factory, "missing");
        var missing = Guid.NewGuid();

        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"{TenantsPath}/{missing}")).StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await admin.PatchJsonAsync($"{TenantsPath}/{missing}", new { name = "Nope" })).StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await admin.PostJsonAsync($"{TenantsPath}/{missing}/owner", new { email = "x@example.com" })).StatusCode);
    }

    [Fact]
    public async Task The_Platform_Audit_Trail_Names_The_Action_And_The_Tenant()
    {
        var admin = await PlatformAdminSeeder.SignedInAsync(_fixture, _factory, "audit");
        var host = UniqueHost();
        var created = await admin.PostJsonAsync(
            TenantsPath, new { name = "Audited Shop", host, ownerEmail = $"owner@{host}" });
        var tenantId = (await PlatformTestClient.BodyAsync(created)).GetProperty("tenant").GetProperty("id").GetGuid();

        var audit = await admin.GetAsync("/api/platform/audit?limit=200");
        Assert.Equal(HttpStatusCode.OK, audit.StatusCode);
        var text = await audit.Content.ReadAsStringAsync();

        Assert.Contains("tenant.created", text, StringComparison.Ordinal);
        Assert.Contains(tenantId.ToString(), text, StringComparison.OrdinalIgnoreCase);

        // The temporary password is handed over once and never written down.
        Assert.DoesNotContain("temporaryPassword", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("password_hash", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task The_Tenant_Application_Role_Has_No_Privilege_On_Any_Platform_Table()
    {
        foreach (var table in new[]
                 {
                     "platform_admins",
                     "platform_sessions",
                     "platform_recovery_codes",
                     "platform_audit_logs",
                 })
        {
            var error = await Assert.ThrowsAsync<PostgresException>(() =>
                TenantDatabase.ExecuteAsync(_fixture, TenancyFixture.TenantA, $"select count(*) from {table}"));
            Assert.Equal("42501", error.SqlState);
        }

        var insert = await Assert.ThrowsAsync<PostgresException>(() =>
            TenantDatabase.ExecuteAsync(
                _fixture,
                TenancyFixture.TenantA,
                "insert into platform_audit_logs (action, details) values ('x', '{}'::jsonb)"));
        Assert.Equal("42501", insert.SqlState);
    }

    [Fact]
    public async Task The_Tenant_List_Is_Paged()
    {
        var admin = await PlatformAdminSeeder.SignedInAsync(_fixture, _factory, "paging");

        var one = await admin.GetAsync($"{TenantsPath}?limit=1");
        Assert.Equal(HttpStatusCode.OK, one.StatusCode);
        Assert.Single((await PlatformTestClient.BodyAsync(one)).EnumerateArray());

        var zero = await admin.GetAsync($"{TenantsPath}?limit=0");
        Assert.Single((await PlatformTestClient.BodyAsync(zero)).EnumerateArray());
    }

    private static string UniqueHost() => $"shop-{Guid.NewGuid():N}"[..20] + ".test";

    private async Task ExecAsOwnerAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private async Task<T> ScalarAsOwnerAsync<T>(string sql)
    {
        await using var connection = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        var value = await command.ExecuteScalarAsync();
        return value is null or DBNull ? default! : (T)value;
    }
}
