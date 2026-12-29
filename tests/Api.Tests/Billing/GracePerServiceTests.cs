using Bdaey.Api.Billing;
using Xunit;

namespace Bdaey.Api.Tests.Billing;

/// <summary>
/// A shop stops module by module: each service carries its own expiry, frozen when the period
/// is billed, and the gate refuses the service whose date has passed. These are the boundary
/// cases of that rule, at the arithmetic the gate uses.
/// </summary>
public sealed class GracePerServiceTests
{
    private static readonly DateTime Now = new(2027, 1, 10, 9, 0, 0, DateTimeKind.Utc);

    private static EntitlementView Row(string service, DateTime? expiresAt) =>
        new(service, 1, EntitlementStates.Granted, null, expiresAt, null);

    [Fact]
    public void A_Service_Is_Expired_On_Its_Grace_Day_And_Not_Before_It()
    {
        // The date it expires on is the first day without it, so the day itself is already over.
        Assert.Equal(
            EntitlementDecision.Expired,
            EntitlementCheck.For(Row(ServiceCodes.Storefront, Now), ServiceCodes.Storefront, Now).Decision);

        Assert.Equal(
            EntitlementDecision.Expired,
            EntitlementCheck.For(Row(ServiceCodes.Storefront, Now.AddSeconds(-1)), ServiceCodes.Storefront, Now).Decision);

        Assert.Equal(
            EntitlementDecision.Allowed,
            EntitlementCheck.For(Row(ServiceCodes.Storefront, Now.AddSeconds(1)), ServiceCodes.Storefront, Now).Decision);
    }

    [Fact]
    public void One_Shop_Can_Be_Past_Its_Online_Grace_While_Its_Branches_Still_Work()
    {
        // Ten days of online grace and twenty of offline, counted from the same renewal date.
        var periodEnd = Now.AddDays(-15);

        var storefront = EntitlementCheck.For(
            Row(ServiceCodes.Storefront, periodEnd.AddDays(10)), ServiceCodes.Storefront, Now);
        var branches = EntitlementCheck.For(
            Row(ServiceCodes.Branches, periodEnd.AddDays(20)), ServiceCodes.Branches, Now);

        Assert.Equal(EntitlementDecision.Expired, storefront.Decision);
        Assert.Equal(periodEnd.AddDays(10), storefront.ExpiresAt);
        Assert.Equal(EntitlementDecision.Allowed, branches.Decision);
    }

    [Fact]
    public void The_Facebook_Module_Stops_On_The_Subscription_End_Because_It_Has_No_Grace()
    {
        var periodEnd = Now.AddDays(-1);
        var terms = new BillingVersion { OnlineGraceDays = 10, OfflineGraceDays = 20 };

        Assert.Equal(0, terms.GraceDaysFor(ServiceCodes.Facebook));
        Assert.Equal(10, terms.GraceDaysFor(ServiceCodes.Storefront));
        Assert.Equal(20, terms.GraceDaysFor(ServiceCodes.Branches));

        var facebook = EntitlementCheck.For(Row(ServiceCodes.Facebook, periodEnd), ServiceCodes.Facebook, Now);
        var storefront = EntitlementCheck.For(
            Row(ServiceCodes.Storefront, periodEnd.AddDays(10)), ServiceCodes.Storefront, Now);

        Assert.Equal(EntitlementDecision.Expired, facebook.Decision);
        Assert.Equal(EntitlementDecision.Allowed, storefront.Decision);
    }

    [Fact]
    public void A_Granted_Service_With_No_Period_Does_Not_Expire()
    {
        var row = new EntitlementView(ServiceCodes.Catalog, 1, EntitlementStates.Granted, null, null, null);

        Assert.Equal(EntitlementDecision.Allowed, EntitlementCheck.For(row, ServiceCodes.Catalog, Now).Decision);
    }
}
