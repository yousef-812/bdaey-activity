namespace Bdaey.Api.Onboarding;

/// <summary>
/// Someone who filled the form at the end of the page: a shop name, the person's name, a phone
/// number, and the coupon they typed if they had one.
///
/// It is not a tenant. Nothing is created for them: the owner calls them back, and the shop is
/// opened from the platform screen once they have talked. That is why an enquiry carries no
/// tenant id and lives in a platform table.
/// </summary>
public class Enquiry
{
    public Guid Id { get; set; }

    public required string ShopName { get; set; }

    public required string OwnerName { get; set; }

    public required string Phone { get; set; }

    /// <summary>The code they typed, as it was normalised. Null when they had none.</summary>
    public string? CouponCode { get; set; }

    /// <summary>
    /// The percentage that code was worth at the moment they submitted, copied here: the
    /// coupon's own row can be edited or used up later, and what the person was promised must
    /// not change with it.
    /// </summary>
    public int? DiscountPercent { get; set; }

    /// <summary>new until someone has called them back.</summary>
    public string Status { get; set; } = "new";

    public DateTime CreatedAt { get; set; }
}

/// <summary>An enquiry as the platform's list shows it.</summary>
public sealed record EnquiryView(
    Guid Id,
    string ShopName,
    string OwnerName,
    string Phone,
    string? CouponCode,
    int? DiscountPercent,
    string Status,
    DateTime CreatedAt);

/// <summary>How a submission ended: stored, refused for a reason, or a coupon that would not work.</summary>
public sealed record EnquiryOutcome(bool Stored, EnquiryView? Enquiry, string? Message);
