using System.Security.Claims;
using Bdaey.Api.Platform;

namespace Bdaey.Api.Onboarding;

/// <summary>
/// Coupons, from both ends.
///
/// - Issuing and listing is a platform screen: the routes are mapped inside the platform's
///   second-factor group, so they answer on the platform host only and only to an
///   administrator who has presented a code.
/// - Checking a coupon is public: the signup form asks the server what a code is worth
///   before the person submits, and the server answers from the table, never from anything
///   the page decided. It is refused on a shop's own host, so a shop's session has no way
///   into it at all.
///
/// Redeeming is not a public route: a use is spent inside the signup submission, in the same
/// transaction that stores the enquiry (see <see cref="CouponStore.RedeemInAsync"/>), so a
/// code cannot be burned by anyone who merely asks.
/// </summary>
public static class CouponEndpoints
{
    /// <summary>Inside the platform group: /api/platform/coupons.</summary>
    public const string PlatformPath = "/coupons";

    public const string PublicCheckPath = "/api/public/coupons/check";

    /// <summary>The prefix every public onboarding route lives under.</summary>
    public const string PublicPrefix = "/api/public";

    /// <summary>The budget the public routes share: no account, so host and address.</summary>
    public const string PublicRateLimitPolicy = "public-onboarding";

    public static IEndpointRouteBuilder MapPublicOnboardingEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(PublicPrefix).AllowAnonymous();
        group.MapGet("/coupons/check", CheckAsync).RequireRateLimiting(PublicRateLimitPolicy);
        group.MapPost("/enquiries", EnquiryEndpoints.SubmitAsync).RequireRateLimiting(PublicRateLimitPolicy);

        return endpoints;
    }

    /// <summary>The platform list: every coupon, newest first, with what state it is in.</summary>
    public static async Task<IResult> ListAsync(
        CouponStore store, int? limit, int? offset, CancellationToken cancellationToken)
    {
        var pageSize = Math.Clamp(limit ?? 50, 1, 200);
        var skip = Math.Max(offset ?? 0, 0);
        return Results.Ok(await store.ListAsync(pageSize, skip, cancellationToken));
    }

    /// <summary>Issues a coupon. A refusal names the rule that was broken, in words.</summary>
    public static async Task<IResult> CreateAsync(
        HttpContext context,
        CouponStore store,
        PlatformStore platform,
        IssueCouponRequest request,
        CancellationToken cancellationToken)
    {
        var adminId = Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
            ? id
            : (Guid?)null;

        if (adminId is null)
        {
            return Results.Unauthorized();
        }

        if (request.DiscountPercent is not { } percent)
        {
            return Results.BadRequest(new { error = CouponRules.PercentMessage });
        }

        if (request.MaxUses is not { } maxUses)
        {
            return Results.BadRequest(new { error = CouponRules.UsesMessage });
        }

        if (request.ExpiresOn is not { } expiresOn)
        {
            return Results.BadRequest(new { error = CouponRules.ExpiryMessage });
        }

        var result = await store.CreateAsync(
            request.Code, percent, maxUses, expiresOn, request.Note, adminId, cancellationToken);

        switch (result.Outcome)
        {
            case CouponWriteOutcome.Ok:
                await platform.WriteAuditAsync(
                    PlatformAuditActions.CouponIssued,
                    adminId,
                    null,
                    new
                    {
                        code = result.Coupon!.Code,
                        discountPercent = result.Coupon.DiscountPercent,
                        maxUses = result.Coupon.MaxUses,
                        expiresOn = result.Coupon.ExpiresOn.ToString("yyyy-MM-dd"),
                    },
                    cancellationToken);

                return Results.Created($"/api/platform/coupons/{result.Coupon.Code}", result.Coupon);

            case CouponWriteOutcome.Conflict:
                return Results.Conflict(new { error = result.Message });

            default:
                return Results.BadRequest(new { error = result.Message });
        }
    }

    /// <summary>
    /// What a code is worth, without spending it. A shop's own host is refused outright: the
    /// public signup routes belong to the platform's front door, not to a storefront.
    /// </summary>
    public static async Task<IResult> CheckAsync(
        HttpContext context,
        string? code,
        CouponStore store,
        PublicHost host,
        CancellationToken cancellationToken)
    {
        if (await host.IsShopAsync(context.Request.Host.Host, cancellationToken))
        {
            return Results.NotFound();
        }

        var decision = await store.CheckAsync(code, cancellationToken);
        return decision.Redeemed
            ? Results.Ok(new { code = CouponRules.NormalizeCode(code), discountPercent = decision.DiscountPercent })
            : Results.BadRequest(new { error = decision.Message });
    }

    /// <summary>What the screen posts to issue one coupon.</summary>
    public sealed record IssueCouponRequest(
        string? Code,
        int? DiscountPercent,
        int? MaxUses,
        DateOnly? ExpiresOn,
        string? Note);
}
