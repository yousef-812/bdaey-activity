using Bdaey.Api.Platform;

namespace Bdaey.Api.Onboarding;

/// <summary>
/// The signup form's two sides: the public submission that stores an enquiry, and the platform
/// list that shows them so nobody reads a database by hand.
///
/// The submission creates nothing but a row: no tenant, no user, no host. The owner calls the
/// person back first, and opening the shop stays the platform screen's job.
/// </summary>
public static class EnquiryEndpoints
{
    /// <summary>Inside the platform group: /api/platform/enquiries.</summary>
    public const string PlatformPath = "/enquiries";

    public const string PublicPath = "/api/public/enquiries";

    /// <summary>The platform list: who asked, in the order they asked.</summary>
    public static async Task<IResult> ListAsync(
        EnquiryStore store, int? limit, int? offset, CancellationToken cancellationToken)
    {
        var pageSize = Math.Clamp(limit ?? 50, 1, 200);
        var skip = Math.Max(offset ?? 0, 0);
        return Results.Ok(await store.ListAsync(pageSize, skip, cancellationToken));
    }

    /// <summary>
    /// Stores one enquiry. A coupon is matched server-side, in the same transaction, and its
    /// percentage comes back so the form can show what the person got; a refusal names the
    /// field or the code, in words.
    /// </summary>
    public static async Task<IResult> SubmitAsync(
        HttpContext context,
        EnquiryStore store,
        PublicHost host,
        EnquiryRequest request,
        CancellationToken cancellationToken)
    {
        if (await host.IsShopAsync(context.Request.Host.Host, cancellationToken))
        {
            return Results.NotFound();
        }

        var outcome = await store.SubmitAsync(
            request.ShopName, request.OwnerName, request.Phone, request.CouponCode, cancellationToken);

        if (!outcome.Stored)
        {
            return Results.BadRequest(new { error = outcome.Message });
        }

        return Results.Created(
            $"/api/platform/enquiries/{outcome.Enquiry!.Id}",
            new
            {
                id = outcome.Enquiry.Id,
                discountPercent = outcome.Enquiry.DiscountPercent,
                message = outcome.Enquiry.DiscountPercent is { } percent
                    ? $"شكرًا. هنكلمك على {outcome.Enquiry.Phone} بخصوص {outcome.Enquiry.ShopName}، وكود الخصم بياخد {percent}% من أول شهر."
                    : $"شكرًا. هنكلمك على {outcome.Enquiry.Phone} بخصوص {outcome.Enquiry.ShopName}.",
            });
    }

    /// <summary>What the form posts.</summary>
    public sealed record EnquiryRequest(
        string? ShopName,
        string? OwnerName,
        string? Phone,
        string? CouponCode);
}
