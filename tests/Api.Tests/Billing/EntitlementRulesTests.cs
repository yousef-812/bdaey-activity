using Bdaey.Api.Billing;
using Xunit;

namespace Bdaey.Api.Tests.Billing;

/// <summary>
/// The rules the subscription work rests on, with no database: what the commission is, what the
/// gate decides about a service, and which grace a service gets. The integration side - a gate
/// that actually answers 403, a ledger row written with an order, a branch refused past the
/// allowance - lives in its own tests; these are the arithmetic and the decision table.
/// </summary>
public sealed class EntitlementRulesTests
{
    [Fact]
    public void Commission_Is_The_Rate_Of_The_Month_Net()
    {
        // A thousand sold, a hundred returned: nine hundred net, two percent of it.
        Assert.Equal(18.00m, CommissionRules.Compute(1_000m, 100m, 0m, 2m));

        // Rounded to the cent, away from zero: 1234.56 x 2% is 24.6912.
        Assert.Equal(24.69m, CommissionRules.Compute(1_234.56m, 0m, 0m, 2m));
    }

    [Fact]
    public void A_Month_That_Returns_More_Than_It_Sold_Owes_Nothing()
    {
        // The base is floored at zero, so a shop is never credited for a loss and never owes
        // commission on money it gave back.
        Assert.Equal(0m, CommissionRules.BaseOf(100m, 200m, 0m));
        Assert.Equal(0m, CommissionRules.Compute(100m, 200m, 0m, 2m));
        Assert.Equal(0m, CommissionRules.Compute(0m, 0m, 0m, 2m));
    }

    [Fact]
    public void Voids_Come_Off_The_Same_Month_And_A_Zero_Rate_Takes_Nothing()
    {
        Assert.Equal(850m, CommissionRules.BaseOf(1_000m, 100m, 50m));
        Assert.Equal(17.00m, CommissionRules.Compute(1_000m, 100m, 50m, 2m));
        Assert.Equal(0m, CommissionRules.Compute(1_000m, 0m, 0m, 0m));
    }

    [Fact]
    public void The_Detail_Carries_The_Numbers_The_Amount_Came_From()
    {
        var detail = CommissionRules.Detail(new DateOnly(2026, 12, 1), 1_000m, 100m, 50m, 2m);

        Assert.Equal(1_000m, detail.Sales);
        Assert.Equal(100m, detail.Returns);
        Assert.Equal(50m, detail.Voids);
        Assert.Equal(850m, detail.Net);
        Assert.Equal(2m, detail.RatePercent);
        Assert.Equal(17.00m, detail.Amount);
    }

    [Fact]
    public void A_Service_With_No_Row_Is_Not_Granted()
    {
        var check = EntitlementCheck.For(null, ServiceCodes.Storefront, DateTime.UtcNow);

        Assert.Equal(EntitlementDecision.NotGranted, check.Decision);
        Assert.Equal(ServiceCodes.Storefront, check.ServiceCode);
    }

    [Fact]
    public void A_Revoked_Service_Is_Not_Granted_Whatever_Its_Dates_Say()
    {
        var row = new EntitlementView(
            ServiceCodes.Storefront, 1, EntitlementStates.Revoked, null, DateTime.UtcNow.AddYears(1), 10);

        var check = EntitlementCheck.For(row, ServiceCodes.Storefront, DateTime.UtcNow);

        Assert.Equal(EntitlementDecision.NotGranted, check.Decision);
    }

    [Fact]
    public void A_Service_Past_Its_Grace_Is_Expired_And_Says_When()
    {
        var expiresAt = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        var row = new EntitlementView(
            ServiceCodes.Branches, 3, EntitlementStates.Granted, expiresAt.AddDays(-20), expiresAt, 20);

        var check = EntitlementCheck.For(row, ServiceCodes.Branches, expiresAt.AddSeconds(1));

        Assert.Equal(EntitlementDecision.Expired, check.Decision);
        Assert.Equal(expiresAt, check.ExpiresAt);
        Assert.Equal(3, check.Quantity);
    }

    [Fact]
    public void The_Expiry_Itself_Is_Already_Over()
    {
        var expiresAt = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        var row = new EntitlementView(
            ServiceCodes.Storefront, 1, EntitlementStates.Granted, null, expiresAt, 10);

        Assert.Equal(EntitlementDecision.Expired, EntitlementCheck.For(row, ServiceCodes.Storefront, expiresAt).Decision);
    }

    [Fact]
    public void A_Service_Inside_Its_Grace_Is_Allowed_And_A_Grant_With_No_Period_Never_Expires()
    {
        var expiresAt = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        var dated = new EntitlementView(
            ServiceCodes.Storefront, 1, EntitlementStates.Granted, null, expiresAt, 10);
        var undated = new EntitlementView(
            ServiceCodes.Storefront, 1, EntitlementStates.Granted, null, null, null);

        Assert.Equal(
            EntitlementDecision.Allowed,
            EntitlementCheck.For(dated, ServiceCodes.Storefront, expiresAt.AddSeconds(-1)).Decision);
        Assert.Equal(
            EntitlementDecision.Allowed,
            EntitlementCheck.For(undated, ServiceCodes.Storefront, expiresAt.AddYears(5)).Decision);
    }

    [Fact]
    public void Each_Service_Gets_Its_Own_Grace()
    {
        var terms = new BillingVersion { OnlineGraceDays = 10, OfflineGraceDays = 20 };

        Assert.Equal(10, terms.GraceDaysFor(ServiceCodes.Storefront));
        Assert.Equal(10, terms.GraceDaysFor(ServiceCodes.Catalog));
        Assert.Equal(10, terms.GraceDaysFor(ServiceCodes.Inventory));
        Assert.Equal(20, terms.GraceDaysFor(ServiceCodes.Branches));
        Assert.Equal(0, terms.GraceDaysFor(ServiceCodes.Facebook));
    }
}
