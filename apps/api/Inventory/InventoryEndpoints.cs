using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using Bdaey.Api.Identity;

namespace Bdaey.Api.Inventory;

/// <summary>
/// The inventory surface: branches, stock and its movements, receipts, adjustments,
/// reservations, transfers and counts.
///
/// Every read needs inventory:read, the documents need inventory:manage, and writing stock
/// off by hand needs inventory:adjust on top of it.
/// </summary>
public static class InventoryEndpoints
{
    public const string BranchesPath = "/api/branches";

    public const string StockPath = "/api/stock";

    public const string ReceiptsPath = "/api/receipts";

    public const string AdjustmentsPath = "/api/adjustments";

    public const string TransfersPath = "/api/transfers";

    public const string CountsPath = "/api/counts";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static IEndpointRouteBuilder MapInventoryEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var branches = endpoints.MapGroup(BranchesPath);
        branches.MapGet(string.Empty, ListBranchesAsync).RequireAuthorization(InventoryPermissions.Read);
        branches.MapPost(string.Empty, CreateBranchAsync).RequireAuthorization(InventoryPermissions.Manage);
        branches.MapPatch("/{id:guid}", UpdateBranchAsync).RequireAuthorization(InventoryPermissions.Manage);

        var stock = endpoints.MapGroup(StockPath);
        stock.MapGet(string.Empty, ListStockAsync).RequireAuthorization(InventoryPermissions.Read);
        stock.MapGet("/movements", ListMovementsAsync).RequireAuthorization(InventoryPermissions.Read);
        stock.MapPost("/reservations", ReserveAsync).RequireAuthorization(InventoryPermissions.Manage);
        stock.MapPost("/reservations/{id:guid}/consume", ConsumeReservationAsync)
            .RequireAuthorization(InventoryPermissions.Manage);
        stock.MapPost("/reservations/{id:guid}/release", ReleaseReservationAsync)
            .RequireAuthorization(InventoryPermissions.Manage);

        endpoints.MapPost(ReceiptsPath, ReceiveAsync).RequireAuthorization(InventoryPermissions.Manage);
        endpoints.MapPost(AdjustmentsPath, AdjustAsync).RequireAuthorization(InventoryPermissions.Adjust);

        var transfers = endpoints.MapGroup(TransfersPath);
        transfers.MapPost(string.Empty, CreateTransferAsync).RequireAuthorization(InventoryPermissions.Manage);
        transfers.MapGet("/{id:guid}", GetTransferAsync).RequireAuthorization(InventoryPermissions.Read);
        transfers.MapPost("/{id:guid}/send", SendTransferAsync).RequireAuthorization(InventoryPermissions.Manage);
        transfers.MapPost("/{id:guid}/receive", ReceiveTransferAsync).RequireAuthorization(InventoryPermissions.Manage);
        transfers.MapPost("/{id:guid}/cancel", CancelTransferAsync).RequireAuthorization(InventoryPermissions.Manage);

        var counts = endpoints.MapGroup(CountsPath);
        counts.MapPost(string.Empty, CreateCountAsync).RequireAuthorization(InventoryPermissions.Manage);
        counts.MapGet("/{id:guid}", GetCountAsync).RequireAuthorization(InventoryPermissions.Read);
        counts.MapPost("/{id:guid}/scan", ScanCountAsync).RequireAuthorization(InventoryPermissions.Manage);
        counts.MapPost("/{id:guid}/apply", ApplyCountAsync).RequireAuthorization(InventoryPermissions.Manage);

        return endpoints;
    }

    private static async Task<IResult> ListBranchesAsync(InventoryService service, CancellationToken cancellationToken) =>
        Results.Json(await service.ListBranchesAsync(cancellationToken), Json);

    private static async Task<IResult> CreateBranchAsync(
        HttpContext context,
        InventoryService service,
        BranchInput request,
        CancellationToken cancellationToken) =>
        Respond(await service.CreateBranchAsync(request, CurrentUserId(context), cancellationToken), created: true);

    private static async Task<IResult> UpdateBranchAsync(
        Guid id,
        HttpContext context,
        InventoryService service,
        BranchInput request,
        CancellationToken cancellationToken) =>
        Respond(await service.UpdateBranchAsync(id, request, CurrentUserId(context), cancellationToken));

    private static async Task<IResult> ListStockAsync(
        InventoryService service,
        Guid? branchId,
        Guid? variantId,
        string? q,
        string? cursor,
        int? limit,
        CancellationToken cancellationToken) =>
        Results.Json(
            await service.ListStockAsync(
                branchId, variantId, q, cursor, limit ?? InventoryRules.DefaultPageSize, cancellationToken),
            Json);

    private static async Task<IResult> ListMovementsAsync(
        InventoryService service,
        Guid? branchId,
        Guid? variantId,
        string? cursor,
        int? limit,
        CancellationToken cancellationToken) =>
        Results.Json(
            await service.ListMovementsAsync(
                branchId, variantId, cursor, limit ?? InventoryRules.DefaultPageSize, cancellationToken),
            Json);

    private static async Task<IResult> ReceiveAsync(
        HttpContext context,
        InventoryService service,
        ReceiptInput request,
        CancellationToken cancellationToken)
    {
        var result = await service.ReceiveAsync(
            request, IdempotencyKey(context), CurrentUserId(context), cancellationToken);

        // A retry that landed on an existing receipt is not a creation, and the status says so.
        return Respond(result, created: result.Value is not { Replayed: true });
    }

    private static async Task<IResult> AdjustAsync(
        HttpContext context,
        InventoryService service,
        AdjustmentInput request,
        CancellationToken cancellationToken) =>
        Respond(await service.AdjustAsync(request, CurrentUserId(context), cancellationToken), created: true);

    private static async Task<IResult> ReserveAsync(
        HttpContext context,
        InventoryService service,
        ReserveInput request,
        CancellationToken cancellationToken) =>
        Respond(await service.ReserveAsync(request, CurrentUserId(context), cancellationToken), created: true);

    private static async Task<IResult> ConsumeReservationAsync(
        Guid id,
        HttpContext context,
        InventoryService service,
        CancellationToken cancellationToken) =>
        Respond(await service.ConsumeReservationAsync(id, CurrentUserId(context), cancellationToken));

    private static async Task<IResult> ReleaseReservationAsync(
        Guid id,
        HttpContext context,
        InventoryService service,
        CancellationToken cancellationToken) =>
        Respond(await service.ReleaseReservationAsync(id, CurrentUserId(context), cancellationToken));

    private static async Task<IResult> CreateTransferAsync(
        HttpContext context,
        InventoryService service,
        TransferInput request,
        CancellationToken cancellationToken) =>
        Respond(await service.CreateTransferAsync(request, CurrentUserId(context), cancellationToken), created: true);

    private static async Task<IResult> GetTransferAsync(
        Guid id,
        InventoryService service,
        CancellationToken cancellationToken) =>
        Respond(await service.GetTransferAsync(id, cancellationToken));

    private static async Task<IResult> SendTransferAsync(
        Guid id,
        HttpContext context,
        InventoryService service,
        CancellationToken cancellationToken) =>
        Respond(await service.SendTransferAsync(id, CurrentUserId(context), cancellationToken));

    private static async Task<IResult> ReceiveTransferAsync(
        Guid id,
        HttpContext context,
        InventoryService service,
        CancellationToken cancellationToken) =>
        Respond(await service.ReceiveTransferAsync(id, CurrentUserId(context), cancellationToken));

    private static async Task<IResult> CancelTransferAsync(
        Guid id,
        HttpContext context,
        InventoryService service,
        CancellationToken cancellationToken) =>
        Respond(await service.CancelTransferAsync(id, CurrentUserId(context), cancellationToken));

    private static async Task<IResult> CreateCountAsync(
        HttpContext context,
        InventoryService service,
        CountInput request,
        CancellationToken cancellationToken) =>
        Respond(await service.CreateCountAsync(request, CurrentUserId(context), cancellationToken), created: true);

    private static async Task<IResult> GetCountAsync(
        Guid id,
        InventoryService service,
        CancellationToken cancellationToken) =>
        Respond(await service.GetCountAsync(id, cancellationToken));

    private static async Task<IResult> ScanCountAsync(
        Guid id,
        HttpContext context,
        InventoryService service,
        CountScanInput request,
        CancellationToken cancellationToken) =>
        Respond(await service.ScanCountAsync(id, request, CurrentUserId(context), cancellationToken));

    private static async Task<IResult> ApplyCountAsync(
        Guid id,
        HttpContext context,
        InventoryService service,
        CancellationToken cancellationToken) =>
        Respond(await service.ApplyCountAsync(id, CurrentUserId(context), cancellationToken));

    /// <summary>
    /// One mapping for every inventory write. Running out of stock is a 409: the request was
    /// well formed and the answer is that the shop does not have it.
    /// </summary>
    private static IResult Respond<T>(InventoryResult<T> result, bool created = false) =>
        result.Outcome switch
        {
            InventoryOutcome.Ok => Results.Json(
                result.Value, Json, statusCode: created ? StatusCodes.Status201Created : StatusCodes.Status200OK),
            InventoryOutcome.NotFound => Results.NotFound(new { error = result.Message }),
            InventoryOutcome.Conflict => Results.Conflict(new { error = result.Message }),
            InventoryOutcome.Insufficient => Results.Conflict(new { error = result.Message }),
            InventoryOutcome.Limited => Results.Json(
                new { error = "branch_limit_not_allowed", granted = result.Granted, message = result.Message },
                statusCode: StatusCodes.Status409Conflict),
            _ => Results.BadRequest(new { error = result.Message }),
        };

    /// <summary>
    /// The caller's Idempotency-Key when it sent one. A retried POST carrying the same key lands
    /// on the receipt it already created instead of posting the goods a second time.
    /// </summary>
    private static string? IdempotencyKey(HttpContext context) =>
        context.Request.Headers.TryGetValue("Idempotency-Key", out var value)
        && !string.IsNullOrWhiteSpace(value.ToString())
            ? value.ToString().Trim()
            : null;

    private static Guid CurrentUserId(HttpContext context) =>
        Guid.Parse(context.User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? throw new InvalidOperationException("The authenticated principal has no user id."));
}
