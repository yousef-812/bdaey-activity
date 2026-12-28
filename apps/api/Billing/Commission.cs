namespace Bdaey.Api.Billing;

/// <summary>
/// One month's commission, with the numbers it was computed from, so the shop can be shown
/// the sum instead of being told an amount. The percentage comes from the billing version in
/// force for that month; this record carries it so an old invoice still explains itself.
/// </summary>
public sealed record CommissionDetail(
    DateOnly Month,
    decimal Sales,
    decimal Returns,
    decimal Voids,
    decimal Net,
    decimal RatePercent,
    decimal Amount);

/// <summary>
/// The commission arithmetic, in one place. The rate is data; the rules are here.
/// </summary>
public static class CommissionRules
{
    /// <summary>
    /// What the percentage applies to: the month's sales, less the returns and voids booked in
    /// the same month. A month whose reversals exceed its sales has nothing to take a share of,
    /// so the base is zero and the shop is not credited for a loss.
    /// </summary>
    public static decimal BaseOf(decimal sales, decimal returns, decimal voids) =>
        Math.Max(0m, sales - returns - voids);

    /// <summary>
    /// The commission itself: the rate applied to the base, rounded to the cent away from zero,
    /// like every other amount the platform stores.
    /// </summary>
    public static decimal Compute(decimal sales, decimal returns, decimal voids, decimal ratePercent)
    {
        var net = BaseOf(sales, returns, voids);
        if (net <= 0m || ratePercent <= 0m)
        {
            return 0m;
        }

        return Math.Round(net * ratePercent / 100m, BillingRules.MoneyScale, MidpointRounding.AwayFromZero);
    }

    public static CommissionDetail Detail(
        DateOnly month, decimal sales, decimal returns, decimal voids, decimal ratePercent) =>
        new(month, sales, returns, voids, BaseOf(sales, returns, voids), ratePercent,
            Compute(sales, returns, voids, ratePercent));
}
