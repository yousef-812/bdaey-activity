using System.Security.Claims;
using System.Text.Json;
using Bdaey.Api.Identity;

namespace Bdaey.Api.Billing;

/// <summary>
/// The commercial terms over HTTP: the six numbers the platform bills from, one row per month
/// they take effect.
///
/// Reading is the platform administrator's and writing is his alone, both behind the platform's
/// MFA policy. A write only ever adds a row: there is no update and no delete, because an
/// invoice carries the version it was priced from and that version has to keep saying what it
/// said. The month is picked by the owner and cannot be in the past; the values in force today
/// stay in force until the month he picked arrives.
/// </summary>
public static class BillingVersionEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static IEndpointRouteBuilder MapBillingVersionEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var platform = endpoints.MapGroup("/api/platform")
            .RequireAuthorization(Platform.PlatformEndpoints.MfaPolicy);

        // The whole history, newest first: the screen shows every version that ever applied,
        // read only, so the owner can see what he changed and when.
        platform.MapGet("/billing/versions", ListAsync);

        // What is in force today, which is the row the next invoice will use.
        platform.MapGet("/billing/versions/current", CurrentAsync);

        platform.MapPost("/billing/versions", CreateAsync);

        return endpoints;
    }

    private static async Task<IResult> ListAsync(BillingVersionStore store, CancellationToken ct) =>
        Results.Json(await store.ListVersionsAsync(ct), Json);

    private static async Task<IResult> CurrentAsync(BillingVersionStore store, CancellationToken ct)
    {
        var version = await store.InForceAsync(DateOnly.FromDateTime(DateTime.UtcNow), ct);
        return version is null
            ? Results.NotFound(new { error = "no terms in force" })
            : Results.Json(version, Json);
    }

    private static async Task<IResult> CreateAsync(
        HttpContext context,
        BillingVersionStore store,
        BillingVersionInput request,
        CancellationToken ct)
    {
        if (!IsJsonContentType(context.Request.ContentType))
        {
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        }

        if (!RequestOrigin.Matches(context.Request))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        if (request.EffectiveYear is not { } year || request.EffectiveMonthOfYear is not { } month
            || month is < 1 or > 12)
        {
            return Results.BadRequest(new { error = "effectiveYear and effectiveMonth (1-12) are required" });
        }

        if (request.BaseMonthlyPrice is null || request.CommissionRatePercent is null
            || request.ExtraBranchMonthlyPrice is null || request.FacebookMonthlyPrice is null
            || request.OnlineGraceDays is null || request.OfflineGraceDays is null)
        {
            return Results.BadRequest(new { error = "all six terms are required" });
        }

        var result = await store.CreateVersionAsync(
            new DateOnly(year, month, 1),
            Money(request.BaseMonthlyPrice.Value),
            Money(request.CommissionRatePercent.Value),
            Money(request.ExtraBranchMonthlyPrice.Value),
            Money(request.FacebookMonthlyPrice.Value),
            request.OnlineGraceDays.Value,
            request.OfflineGraceDays.Value,
            CurrentAdminId(context),
            ct);

        return result.Outcome switch
        {
            BillingVersionOutcome.Ok => Results.Json(result, Json, statusCode: StatusCodes.Status201Created),
            BillingVersionOutcome.AlreadyExists => Results.Conflict(new { error = "duplicate_month" }),
            BillingVersionOutcome.InvalidMonth => Results.BadRequest(new { error = "past_month" }),
            _ => Results.BadRequest(new { error = result.Message }),
        };
    }

    private static decimal Money(decimal amount) =>
        Math.Round(amount, BillingRules.MoneyScale, MidpointRounding.AwayFromZero);

    private static bool IsJsonContentType(string? contentType) =>
        contentType is not null &&
        contentType.Split(';')[0].Trim().Equals("application/json", StringComparison.OrdinalIgnoreCase);

    private static Guid? CurrentAdminId(HttpContext context) =>
        Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    /// <summary>
    /// The six terms and the month they start in. The month is two numbers rather than a date
    /// string so a screen can send what the owner picked without inventing a day.
    /// </summary>
    private sealed record BillingVersionInput(
        decimal? BaseMonthlyPrice,
        decimal? CommissionRatePercent,
        decimal? ExtraBranchMonthlyPrice,
        decimal? FacebookMonthlyPrice,
        int? OnlineGraceDays,
        int? OfflineGraceDays,
        int? EffectiveYear,
        int? EffectiveMonthOfYear);
}
