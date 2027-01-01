using System.Net;
using Bdaey.Api.Tests.Platform;
using Bdaey.Api.Tests.Tenancy;
using Xunit;

namespace Bdaey.Api.Tests.Billing;

/// <summary>
/// The two prices that were wrong, read from the terms actually in force rather than from the
/// seed: 100 EGP a month for a branch beyond the two included, and 500 for the Facebook module.
///
/// The platform's grant questions quote these numbers, so a screen that offers the Facebook
/// module tells the owner what it will bill. That is why the assertion is on the API the screen
/// reads, not on the seed file.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class BillingPriceTests : IClassFixture<TenancyApiFactory>
{
    private readonly TenancyFixture _fixture;
    private readonly TenancyApiFactory _factory;

    public BillingPriceTests(TenancyFixture fixture, TenancyApiFactory factory)
    {
        _fixture = fixture;
        _factory = factory;
    }

    [Fact]
    public async Task The_Terms_In_Force_Bill_100_A_Branch_And_500_For_Facebook()
    {
        var admin = await PlatformAdminSeeder.SignedInAsync(_fixture, _factory, "prices");

        var response = await admin.GetAsync("/api/platform/billing/versions/current");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var terms = await PlatformTestClient.BodyAsync(response);
        Assert.Equal(400m, terms.GetProperty("baseMonthlyPrice").GetDecimal());
        Assert.Equal(2m, terms.GetProperty("commissionRatePercent").GetDecimal());
        Assert.Equal(100m, terms.GetProperty("extraBranchMonthlyPrice").GetDecimal());
        Assert.Equal(500m, terms.GetProperty("facebookMonthlyPrice").GetDecimal());
    }
}
