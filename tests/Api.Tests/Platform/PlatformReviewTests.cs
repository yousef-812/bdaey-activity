using System.Net;
using Bdaey.Api.Platform;
using Bdaey.Api.Tests.Tenancy;
using Xunit;

namespace Bdaey.Api.Tests.Platform;

/// <summary>
/// The 3.3 review findings: a password alone cannot replace the second factor, the code
/// cannot be guessed and a fresh login does not hand the guesses back, and two removals at
/// once cannot empty a tenant's domains.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class PlatformReviewTests : IClassFixture<TenancyApiFactory>
{
    private readonly TenancyApiFactory _factory;
    private readonly TenancyFixture _fixture;

    public PlatformReviewTests(TenancyApiFactory factory, TenancyFixture fixture)
    {
        _factory = factory;
        _fixture = fixture;
    }

    [Fact]
    public async Task A_Password_Only_Session_Cannot_Replace_The_Second_Factor()
    {
        // An administrator enrolls through the normal path, and is then attacked by someone
        // who has nothing but the password.
        var victimEmail = PlatformAdminSeeder.UniqueEmail("victim");
        var victimId = await PlatformAdminSeeder.CreateAsync(_fixture, victimEmail);
        var attacker = PlatformTestClient.Create(_factory);
        Assert.Equal(HttpStatusCode.OK, (await attacker.LoginAsync(victimEmail, PlatformAdminSeeder.Password)).StatusCode);

        var setup = await attacker.PostJsonAsync(PlatformEndpoints.TotpSetupPath);
        Assert.Equal(HttpStatusCode.OK, setup.StatusCode);
        var secret = (await PlatformTestClient.BodyAsync(setup)).GetProperty("secret").GetString()!;
        var code = Totp.Compute(secret, Totp.StepAt(DateTimeOffset.UtcNow));
        var confirm = await attacker.PostJsonAsync(PlatformEndpoints.TotpConfirmPath, new { code });
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);

        var sealedBefore = await PlatformAdminSeeder.ReadAsync<byte[]>(_fixture, victimId, "totp_secret");

        // Now only the password is known. Setup and confirm must both refuse.
        var second = PlatformTestClient.Create(_factory);
        Assert.Equal(HttpStatusCode.OK, (await second.LoginAsync(victimEmail, PlatformAdminSeeder.Password)).StatusCode);

        Assert.Equal(HttpStatusCode.Conflict, (await second.PostJsonAsync(PlatformEndpoints.TotpSetupPath)).StatusCode);

        // Confirm refuses too, either because the account is already enrolled or because the
        // step that code belonged to was consumed when it was first used. Both are refusals;
        // what matters is that nothing changed.
        var secondConfirm = await second.PostJsonAsync(PlatformEndpoints.TotpConfirmPath, new { code });
        Assert.True(
            secondConfirm.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.Unauthorized,
            $"confirm answered {(int)secondConfirm.StatusCode}");

        var sealedAfter = await PlatformAdminSeeder.ReadAsync<byte[]>(_fixture, victimId, "totp_secret");
        Assert.Equal(sealedBefore, sealedAfter);
    }

    [Fact]
    public async Task Parallel_Wrong_Codes_Are_Counted_And_A_Fresh_Login_Does_Not_Reset_Them()
    {
        var email = PlatformAdminSeeder.UniqueEmail("guess");
        var adminId = await PlatformAdminSeeder.CreateAsync(_fixture, email);

        // Enrolled through the normal path, so the account has a confirmed factor.
        var enrolled = PlatformTestClient.Create(_factory);
        Assert.Equal(HttpStatusCode.OK, (await enrolled.LoginAsync(email, PlatformAdminSeeder.Password)).StatusCode);
        var setup = await enrolled.PostJsonAsync(PlatformEndpoints.TotpSetupPath);
        var secret = (await PlatformTestClient.BodyAsync(setup)).GetProperty("secret").GetString()!;
        var confirm = await enrolled.PostJsonAsync(
            PlatformEndpoints.TotpConfirmPath,
            new { code = Totp.Compute(secret, Totp.StepAt(DateTimeOffset.UtcNow)) });
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);

        // Six wrong codes at once: the reservations are counted by the database, so the
        // budget cannot be overrun by requests that all read it first.
        var session = PlatformTestClient.Create(_factory);
        Assert.Equal(HttpStatusCode.OK, (await session.LoginAsync(email, PlatformAdminSeeder.Password)).StatusCode);

        var attempts = Enumerable.Range(0, 6)
            .Select(index => session.PostJsonAsync(PlatformEndpoints.TotpPath, new { code = $"00000{index}" }))
            .ToArray();
        var results = await Task.WhenAll(attempts);
        Assert.All(results, response => Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode));

        var counted = await PlatformAdminSeeder.ReadAsync<int>(_fixture, adminId, "totp_failed_count");
        Assert.InRange(counted, 1, 5);

        var lockedUntil = await PlatformAdminSeeder.ReadAsync<DateTime?>(_fixture, adminId, "totp_locked_until");
        Assert.NotNull(lockedUntil);

        // A correct password does not give the guesses back: the lock is still there.
        var again = PlatformTestClient.Create(_factory);
        Assert.Equal(HttpStatusCode.OK, (await again.LoginAsync(email, PlatformAdminSeeder.Password)).StatusCode);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await again.PostJsonAsync(PlatformEndpoints.TotpPath, new { code = "999999" })).StatusCode);

        var stillLocked = await PlatformAdminSeeder.ReadAsync<DateTime?>(_fixture, adminId, "totp_locked_until");
        Assert.NotNull(stillLocked);
    }

    [Fact]
    public async Task Two_Parallel_Domain_Removals_Cannot_Empty_A_Tenant()
    {
        var admin = await PlatformAdminSeeder.SignedInAsync(_fixture, _factory, "domains");

        var host = $"review-{Guid.NewGuid():N}"[..20];
        var created = await admin.PostJsonAsync(PlatformEndpoints.TenantsPath, new
        {
            name = "Review Shop",
            host = $"{host}.test",
            ownerEmail = $"owner-{Guid.NewGuid():N}"[..24] + "@review.test",
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var tenantId = (await PlatformTestClient.BodyAsync(created))
            .GetProperty("tenant").GetProperty("id").GetGuid();

        var secondHost = $"{host}-2.test";
        Assert.Equal(
            HttpStatusCode.OK,
            (await admin.PostJsonAsync($"{PlatformEndpoints.TenantsPath}/{tenantId}/domains", new { host = secondHost })).StatusCode);

        var first = PlatformTestClient.Create(_factory);
        var other = PlatformTestClient.Create(_factory);
        first.UseSession(admin.Cookie!, admin.CsrfToken!);
        other.UseSession(admin.Cookie!, admin.CsrfToken!);

        var removals = await Task.WhenAll(
            first.DeleteAsync($"{PlatformEndpoints.TenantsPath}/{tenantId}/domains/{host}.test"),
            other.DeleteAsync($"{PlatformEndpoints.TenantsPath}/{tenantId}/domains/{secondHost}"));

        var succeeded = removals.Count(response => response.IsSuccessStatusCode);
        Assert.Equal(1, succeeded);

        var after = await PlatformTestClient.BodyAsync(
            await admin.GetAsync($"{PlatformEndpoints.TenantsPath}/{tenantId}"));
        Assert.Equal(1, after.GetProperty("domains").GetArrayLength());
    }
}
