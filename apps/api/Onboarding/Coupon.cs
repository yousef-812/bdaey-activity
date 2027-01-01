namespace Bdaey.Api.Onboarding;

/// <summary>
/// A discount code the platform hands out: a percentage off the first month, for a set
/// number of uses, until a set day.
///
/// It is a platform table, not a tenant table: there is no shop to scope a coupon to, the
/// application role has no grant on it, and it is reachable from the platform host (issuing
/// and listing) and from the public signup endpoints (checking and redeeming). Both go
/// through the platform connection, the way the shop's own account reads its invoices.
/// </summary>
public class Coupon
{
    /// <summary>Normalised to upper case, so a person can type it either way.</summary>
    public required string Code { get; set; }

    /// <summary>Whole percent, 1 to 100. Enforced by a check constraint as well as in code.</summary>
    public int DiscountPercent { get; set; }

    /// <summary>How many signups may redeem it. A redemption is one used use.</summary>
    public int MaxUses { get; set; }

    /// <summary>How many times it has been redeemed. Never above <see cref="MaxUses"/>.</summary>
    public int UsedCount { get; set; }

    /// <summary>
    /// The last day it works, in the shop's own calendar: a coupon issued "until the 30th"
    /// is good through the 30th, which is what the person who issued it means.
    /// </summary>
    public DateOnly ExpiresOn { get; set; }

    public DateTime CreatedAt { get; set; }

    /// <summary>The administrator who issued it, when the row came from the platform screen.</summary>
    public Guid? CreatedBy { get; set; }

    /// <summary>Why it was issued, in the administrator's words. Optional.</summary>
    public string? Note { get; set; }
}

/// <summary>A coupon as the platform screen and the signup form see it.</summary>
public sealed record CouponView(
    string Code,
    int DiscountPercent,
    int MaxUses,
    int UsedCount,
    DateOnly ExpiresOn,
    DateTime CreatedAt,
    string? Note,
    string State);

/// <summary>
/// The answer to "can this coupon be used": either the percentage it takes off, or a
/// sentence a person can read. The sentence is the whole point: a form shows it as it is.
/// </summary>
public sealed record CouponDecision(bool Redeemed, int? DiscountPercent, string? Message)
{
    public static CouponDecision Yes(int percent) => new(true, percent, null);

    public static CouponDecision No(string message) => new(false, null, message);
}
