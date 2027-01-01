using System.Net;
using Bdaey.Api.Onboarding;
using Bdaey.Api.Tests.Identity;
using Bdaey.Api.Tests.Platform;
using Bdaey.Api.Tests.Tenancy;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Xunit;

namespace Bdaey.Api.Tests.Onboarding;

/// <summary>
/// Coupons: issuing them on the platform, and spending them where a signup does.
///
/// The redemption tests drive <see cref="CouponStore"/> against the real database with the
/// real platform role, because that is the code the signup submission runs: the check and the
/// count are one statement, and the point of the test is what the table says afterwards. The
/// creation rules and the host refusal go through the API, because that is where an
/// administrator and a shop actually meet them.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class CouponTests : IClassFixture<TenancyApiFactory>
{
    /// <summary>A host that is not a shop and not the platform: the marketing site's job.</summary>
    private const string PublicHost = "bdaey.test";

    private readonly TenancyFixture _fixture;
    private readonly TenancyApiFactory _factory;

    public CouponTests(TenancyFixture fixture, TenancyApiFactory factory)
    {
        _fixture = fixture;
        _factory = factory;
    }

    [Fact]
    public async Task A_Coupon_Redeems_Once_And_Stops_At_Its_Cap()
    {
        var code = await SeedAsync(percent: 25, maxUses: 1, expiresOn: Today.AddDays(7));

        var first = await Store().RedeemAsync(code, CancellationToken.None);
        Assert.True(first.Redeemed);
        Assert.Equal(25, first.DiscountPercent);

        var second = await Store().RedeemAsync(code, CancellationToken.None);
        Assert.False(second.Redeemed);
        Assert.Equal(CouponRules.UsedUpMessage, second.Message);
        Assert.Equal(1, await UsedCountAsync(code));
    }

    [Fact]
    public async Task Only_One_Of_Four_Redemptions_Arriving_Together_Takes_The_Last_Use()
    {
        var code = await SeedAsync(percent: 10, maxUses: 1, expiresOn: Today.AddDays(7));

        var attempts = await Task.WhenAll(
            Enumerable.Range(0, 4).Select(_ => Store().RedeemAsync(code, CancellationToken.None)));

        Assert.Single(attempts, attempt => attempt.Redeemed);
        Assert.Equal(3, attempts.Count(attempt => attempt.Message == CouponRules.UsedUpMessage));
        Assert.Equal(1, await UsedCountAsync(code));
    }

    [Fact]
    public async Task An_Expired_Coupon_Is_Refused_And_Keeps_Its_Uses()
    {
        var code = await SeedAsync(percent: 50, maxUses: 5, expiresOn: Today.AddDays(-1));

        var decision = await Store().RedeemAsync(code, CancellationToken.None);

        Assert.False(decision.Redeemed);
        Assert.Equal(CouponRules.ExpiredMessage, decision.Message);
        Assert.Equal(0, await UsedCountAsync(code));
    }

    [Fact]
    public async Task A_Percentage_Outside_One_To_A_Hundred_Is_Refused_At_Creation()
    {
        var admin = await PlatformAdminSeeder.SignedInAsync(_fixture, _factory, "coupon-percent");

        foreach (var percent in new[] { 0, 101, -5 })
        {
            var response = await admin.PostJsonAsync("/api/platform/coupons", new
            {
                code = $"BAD{Math.Abs(percent)}-{Guid.NewGuid():N}"[..12].ToUpperInvariant(),
                discountPercent = percent,
                maxUses = 5,
                expiresOn = Today.AddDays(30).ToString("yyyy-MM-dd"),
            });

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var body = await PlatformTestClient.BodyAsync(response);
            Assert.Equal(CouponRules.PercentMessage, body.GetProperty("error").GetString());
        }

        // The two ends of the range are allowed, so the rule refuses what it says it refuses.
        foreach (var percent in new[] { CouponRules.MinDiscountPercent, CouponRules.MaxDiscountPercent })
        {
            var response = await admin.PostJsonAsync("/api/platform/coupons", new
            {
                discountPercent = percent,
                maxUses = 5,
                expiresOn = Today.AddDays(30).ToString("yyyy-MM-dd"),
            });

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            var body = await PlatformTestClient.BodyAsync(response);
            Assert.Equal(percent, body.GetProperty("discountPercent").GetInt32());
            Assert.Equal("active", body.GetProperty("state").GetString());
        }
    }

    [Fact]
    public async Task A_Shop_Cannot_Reach_The_Coupon_Routes_At_All()
    {
        var code = await SeedAsync(percent: 30, maxUses: 5, expiresOn: Today.AddDays(7));

        // A signed-in shop owner, on the shop's own host, with the shop's own cookie.
        var shop = AuthTestClient.Create(_factory, TenancyFixture.HostA);
        var login = await shop.LoginAsync(TenancyFixture.AcmeOwnerEmail, TenancyFixture.Password);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        // The public coupon check belongs to the platform's front door, not to a storefront.
        var check = await shop.GetAsync($"/api/public/coupons/check?code={code}");
        Assert.Equal(HttpStatusCode.NotFound, check.StatusCode);

        // And the coupon screen is not on a shop host either, session or no session.
        var platform = await shop.GetAsync("/api/platform/coupons");
        Assert.Equal(HttpStatusCode.NotFound, platform.StatusCode);

        // Nothing was spent by either attempt.
        Assert.Equal(0, await UsedCountAsync(code));
    }

    [Fact]
    public async Task The_Public_Check_Shows_The_Discount_Without_Spending_A_Use()
    {
        var code = await SeedAsync(percent: 40, maxUses: 1, expiresOn: Today.AddDays(7));

        var visitor = AuthTestClient.Create(_factory, PublicHost);

        for (var attempt = 0; attempt < 2; attempt++)
        {
            var response = await visitor.GetAsync($"/api/public/coupons/check?code={code}");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = await PlatformTestClient.BodyAsync(response);
            Assert.Equal(40, body.GetProperty("discountPercent").GetInt32());
        }

        Assert.Equal(0, await UsedCountAsync(code));

        var unknown = await visitor.GetAsync("/api/public/coupons/check?code=NOPE-NOPE");
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        var refusal = await PlatformTestClient.BodyAsync(unknown);
        Assert.Equal(CouponRules.UnknownMessage, refusal.GetProperty("error").GetString());
    }

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    private CouponStore Store() =>
        new(
            new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Platform"] = _fixture.PlatformConnectionString,
                })
                .Build(),
            TimeProvider.System);

    /// <summary>Writes a coupon the way the migration would find one, without going through the API.</summary>
    private async Task<string> SeedAsync(int percent, int maxUses, DateOnly expiresOn)
    {
        var code = $"T{Guid.NewGuid():N}"[..10].ToUpperInvariant();

        await using var connection = new NpgsqlConnection(_fixture.PlatformConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            insert into coupons (code, discount_percent, max_uses, expires_on)
            values (@code, @percent, @maxUses, @expiresOn)
            """;
        command.Parameters.AddWithValue("@code", code);
        command.Parameters.AddWithValue("@percent", percent);
        command.Parameters.AddWithValue("@maxUses", maxUses);
        command.Parameters.AddWithValue("@expiresOn", expiresOn);
        await command.ExecuteNonQueryAsync();

        return code;
    }

    private async Task<int> UsedCountAsync(string code)
    {
        await using var connection = new NpgsqlConnection(_fixture.PlatformConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "select used_count from coupons where code = @code";
        command.Parameters.AddWithValue("@code", code);
        return (int)(await command.ExecuteScalarAsync())!;
    }
}
