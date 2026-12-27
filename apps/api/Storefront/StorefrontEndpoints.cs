using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using Bdaey.Api.Identity;

namespace Bdaey.Api.Storefront;

/// <summary>
/// The storefront, and the shop's side of it.
///
/// The `/api/store` group is the only anonymous surface in this build: it answers with
/// storefront types, which have no field for a cost, a stock number or a draft product. The
/// staff endpoints sit behind permissions like everything else.
/// </summary>
public static class StorefrontEndpoints
{
    public const string StorePath = "/api/store";

    public const string OrdersPath = "/api/orders";

    public const string SettingsPath = "/api/store-settings";

    /// <summary>Ten orders or quotes per ten minutes per address.</summary>
    public const string OrderRateLimitPolicy = "store-orders";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static IEndpointRouteBuilder MapStorefrontEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var store = endpoints.MapGroup(StorePath);

        store.MapGet("/profile", GetProfileAsync).AllowAnonymous();
        store.MapGet("/home", GetHomeAsync).AllowAnonymous();
        store.MapGet("/categories", ListCategoriesAsync).AllowAnonymous();
        store.MapGet("/products", ListProductsAsync).AllowAnonymous();
        store.MapGet("/products/{slug}", GetProductAsync).AllowAnonymous();
        store.MapGet("/zones", ListZonesAsync).AllowAnonymous();

        store.MapPost("/cart/quote", QuoteAsync)
            .AllowAnonymous()
            .RequireRateLimiting(OrderRateLimitPolicy);

        // A guest has no session and so no CSRF token to send. The token check is waived by
        // this endpoint's own metadata, and the Origin check still applies inside the
        // middleware, so a page on another site cannot post an order here.
        store.MapPost("/orders", CreateOrderAsync)
            .AllowAnonymous()
            .WithMetadata(new CsrfExemptAttribute())
            .RequireRateLimiting(OrderRateLimitPolicy);

        store.MapPost("/orders/track", TrackAsync)
            .AllowAnonymous()
            .RequireRateLimiting(OrderRateLimitPolicy);

        var orders = endpoints.MapGroup(OrdersPath);
        orders.MapGet(string.Empty, ListOrdersAsync).RequireAuthorization(StorefrontPermissions.OrdersRead);
        orders.MapGet("/{id:guid}", GetOrderAsync).RequireAuthorization(StorefrontPermissions.OrdersRead);

        foreach (var (step, status) in new[]
                 {
                     ("confirm", OrderStatus.Confirmed),
                     ("cancel", OrderStatus.Cancelled),
                     ("ship", OrderStatus.Shipped),
                     ("deliver", OrderStatus.Delivered),
                     ("return", OrderStatus.Returned),
                 })
        {
            orders.MapPost($"/{{id:guid}}/{step}", (Guid id, HttpContext context, OrderService service, TransitionRequest? request, CancellationToken ct) =>
                    TransitionAsync(id, status, context, service, request, ct))
                .RequireAuthorization(StorefrontPermissions.OrdersManage);
        }

        orders.MapPost("/{id:guid}/mark-paid", MarkPaidAsync)
            .RequireAuthorization(StorefrontPermissions.OrdersManage);

        var settings = endpoints.MapGroup(SettingsPath);
        settings.MapPatch("/profile", UpdateProfileAsync).RequireAuthorization(StorefrontPermissions.StoreManage);
        settings.MapPut("/sections", ReplaceSectionsAsync).RequireAuthorization(StorefrontPermissions.StoreManage);
        settings.MapPut("/zones", UpsertZoneAsync).RequireAuthorization(StorefrontPermissions.StoreManage);
        settings.MapGet("/blocklist", ListBlockedAsync).RequireAuthorization(StorefrontPermissions.StoreManage);
        settings.MapPost("/blocklist", BlockAsync).RequireAuthorization(StorefrontPermissions.StoreManage);
        settings.MapDelete("/blocklist/{phone}", UnblockAsync).RequireAuthorization(StorefrontPermissions.StoreManage);

        return endpoints;
    }

    private static async Task<IResult> GetProfileAsync(StorefrontService service, CancellationToken ct) =>
        Results.Json(await service.GetProfileAsync(ct), Json);

    private static async Task<IResult> GetHomeAsync(StorefrontService service, CancellationToken ct) =>
        Results.Json(await service.GetHomeAsync(ct), Json);

    private static async Task<IResult> ListCategoriesAsync(StorefrontService service, CancellationToken ct) =>
        Results.Json(await service.ListCategoriesAsync(ct), Json);

    private static async Task<IResult> ListProductsAsync(
        StorefrontService service,
        string? q,
        Guid? category,
        string? cursor,
        int? limit,
        CancellationToken ct) =>
        Results.Json(
            await service.ListProductsAsync(q, category, cursor, limit ?? 24, ct), Json);

    private static async Task<IResult> GetProductAsync(string slug, StorefrontService service, CancellationToken ct)
    {
        var product = await service.GetProductAsync(slug, ct);
        return product is null
            ? Results.NotFound(new { error = "no such product" })
            : Results.Json(product, Json);
    }

    private static async Task<IResult> ListZonesAsync(StorefrontService service, CancellationToken ct) =>
        Results.Json(await service.ListZonesAsync(ct), Json);

    private static async Task<IResult> QuoteAsync(
        OrderService service,
        StoreOrderInput request,
        CancellationToken ct) =>
        Respond(await service.QuoteAsync(request, ct));

    private static async Task<IResult> CreateOrderAsync(
        OrderService service,
        StoreOrderInput request,
        CancellationToken ct) =>
        Respond(await service.CreateAsync(request, ct), created: true);

    private static async Task<IResult> TrackAsync(
        OrderService service,
        OrderTrackInput request,
        CancellationToken ct) =>
        Respond(await service.TrackAsync(request, ct));

    private static async Task<IResult> ListOrdersAsync(
        OrderService service,
        string? status,
        string? cursor,
        int? limit,
        CancellationToken ct)
    {
        if (status is not null && !OrderStatus.All.Contains(status, StringComparer.Ordinal))
        {
            return Results.BadRequest(new { error = $"status must be one of: {string.Join(", ", OrderStatus.All)}" });
        }

        return Results.Json(
            await service.ListAsync(status, cursor, limit ?? StorefrontRules.DefaultPageSize, ct), Json);
    }

    private static async Task<IResult> GetOrderAsync(Guid id, OrderService service, CancellationToken ct) =>
        Respond(await service.GetAsync(id, ct));

    private static async Task<IResult> TransitionAsync(
        Guid id,
        string to,
        HttpContext context,
        OrderService service,
        TransitionRequest? request,
        CancellationToken ct) =>
        Respond(await service.TransitionAsync(
            id, to, request?.Note, request?.Sellable ?? false, CurrentUserId(context), ct));

    private static async Task<IResult> MarkPaidAsync(
        Guid id,
        HttpContext context,
        OrderService service,
        CancellationToken ct) =>
        Respond(await service.MarkPaidAsync(id, CurrentUserId(context), ct));

    private static async Task<IResult> UpdateProfileAsync(
        HttpContext context,
        StorefrontService service,
        StoreProfileInput request,
        CancellationToken ct) =>
        Respond(await service.UpdateProfileAsync(request, CurrentUserId(context), ct));

    private static async Task<IResult> ReplaceSectionsAsync(
        HttpContext context,
        StorefrontService service,
        List<HomeSectionInput> request,
        CancellationToken ct) =>
        Respond(await service.ReplaceSectionsAsync(request, CurrentUserId(context), ct));

    private static async Task<IResult> UpsertZoneAsync(
        HttpContext context,
        StorefrontService service,
        ShippingZoneInput request,
        CancellationToken ct) =>
        Respond(await service.UpsertZoneAsync(request, CurrentUserId(context), ct));

    private static async Task<IResult> ListBlockedAsync(StorefrontService service, CancellationToken ct) =>
        Results.Json(await service.ListBlockedPhonesAsync(ct), Json);

    private static async Task<IResult> BlockAsync(
        HttpContext context,
        StorefrontService service,
        BlockedPhoneInput request,
        CancellationToken ct) =>
        Respond(await service.BlockPhoneAsync(request, CurrentUserId(context), ct), created: true);

    private static async Task<IResult> UnblockAsync(
        string phone,
        HttpContext context,
        StorefrontService service,
        CancellationToken ct) =>
        Respond(await service.UnblockPhoneAsync(phone, CurrentUserId(context), ct));

    private static IResult Respond<T>(StoreResult<T> result, bool created = false) =>
        result.Outcome switch
        {
            StoreOutcome.Ok => Results.Json(
                result.Value, Json, statusCode: created ? StatusCodes.Status201Created : StatusCodes.Status200OK),
            StoreOutcome.NotFound => Results.NotFound(new { error = result.Message }),
            StoreOutcome.Conflict => Results.Conflict(new { error = result.Message }),
            StoreOutcome.Unavailable => Results.Conflict(new { error = result.Message }),
            _ => Results.BadRequest(new { error = result.Message }),
        };

    private static Guid CurrentUserId(HttpContext context) =>
        Guid.Parse(context.User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? throw new InvalidOperationException("The authenticated principal has no user id."));

    /// <summary>What a shop sends with a status change.</summary>
    private sealed record TransitionRequest(string? Note, bool? Sellable);
}

/// <summary>
/// Marks an endpoint whose callers cannot carry a CSRF token, because they have no session.
/// The token check is skipped for exactly these endpoints and the Origin check is not: an
/// order posted from another site is still refused.
/// </summary>
public interface ICsrfExempt
{
}

/// <summary>The metadata that makes an endpoint CSRF exempt.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class CsrfExemptAttribute : Attribute, ICsrfExempt
{
}
