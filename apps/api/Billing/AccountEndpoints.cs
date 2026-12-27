using System.Security.Claims;
using System.Text.Json;
using Bdaey.Api.Identity;

namespace Bdaey.Api.Billing;

/// <summary>
/// A shop's own account pages: what it subscribes to, what it owes, what it used, and the
/// tickets it opened with the platform.
///
/// Owner only. Every endpoint here reads through <see cref="AccountStore"/>, which takes the
/// tenant from the host the request arrived on, so no route or body carries a tenant id.
/// These are reads plus a ticket the owner writes; the account stays reachable while the shop
/// is read-only, which is the point of the read-only state.
/// </summary>
public static class AccountEndpoints
{
    public const string AccountPath = "/api/account";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static IEndpointRouteBuilder MapAccountEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var account = endpoints.MapGroup(AccountPath).RequireAuthorization(Permissions.AccountRead);

        account.MapGet("/services", ListServicesAsync);
        account.MapGet("/invoices", ListInvoicesAsync);
        account.MapGet("/usage", ListUsageAsync);
        account.MapGet("/tickets", ListTicketsAsync);
        account.MapGet("/tickets/{id:guid}", GetTicketAsync);
        account.MapPost("/tickets", CreateTicketAsync);
        account.MapPost("/tickets/{id:guid}/messages", AddMessageAsync);
        account.MapGet("/notifications", ListNotificationsAsync);
        account.MapPost("/notifications/{id:guid}/read", ReadNotificationAsync);

        return endpoints;
    }

    private static async Task<IResult> ListNotificationsAsync(AccountStore store, CancellationToken ct) =>
        Results.Json(await store.ListNotificationsAsync(ct), Json);

    private static async Task<IResult> ReadNotificationAsync(
        Guid id, AccountStore store, CancellationToken ct)
    {
        var marked = await store.MarkNotificationReadAsync(id, ct);
        return marked ? Results.NoContent() : Results.NotFound(new { error = "no such notification" });
    }

    private static async Task<IResult> ListServicesAsync(AccountStore store, CancellationToken ct) =>
        Results.Json(await store.ListServicesAsync(ct), Json);

    private static async Task<IResult> ListInvoicesAsync(int? limit, AccountStore store, CancellationToken ct) =>
        Results.Json(await store.ListInvoicesAsync(limit ?? 50, ct), Json);

    private static async Task<IResult> ListUsageAsync(
        DateOnly? from,
        DateOnly? to,
        AccountStore store,
        CancellationToken ct)
    {
        var end = to ?? DateOnly.FromDateTime(DateTime.UtcNow);
        var start = from ?? end.AddDays(-29);
        if (end < start)
        {
            return Results.BadRequest(new { error = "to must be on or after from" });
        }

        return Results.Json(await store.ListUsageAsync(start, end, ct), Json);
    }

    private static async Task<IResult> ListTicketsAsync(AccountStore store, CancellationToken ct) =>
        Results.Json(await store.ListTicketsAsync(ct), Json);

    private static async Task<IResult> GetTicketAsync(Guid id, AccountStore store, CancellationToken ct)
    {
        var found = await store.GetTicketAsync(id, ct);
        return found is null
            ? Results.NotFound(new { error = "no such ticket" })
            : Results.Json(new { ticket = found.Value.Ticket, messages = found.Value.Messages }, Json);
    }

    private static async Task<IResult> CreateTicketAsync(
        HttpContext context,
        AccountStore store,
        TicketRequest request,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Subject) || string.IsNullOrWhiteSpace(request.Body))
        {
            return Results.BadRequest(new { error = "subject and body are required" });
        }

        var id = await store.CreateTicketAsync(
            request.Subject.Trim(), request.Body.Trim(), CurrentUserId(context), ct);
        return Results.Json(new { id }, Json, statusCode: StatusCodes.Status201Created);
    }

    private static async Task<IResult> AddMessageAsync(
        Guid id,
        HttpContext context,
        AccountStore store,
        TicketMessageRequest request,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Body))
        {
            return Results.BadRequest(new { error = "body is required" });
        }

        var added = await store.AddMessageAsync(id, request.Body.Trim(), CurrentUserId(context), ct);
        return added ? Results.NoContent() : Results.NotFound(new { error = "no such ticket" });
    }

    private static Guid CurrentUserId(HttpContext context) =>
        Guid.Parse(context.User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? throw new InvalidOperationException("The authenticated principal has no user id."));

    private sealed record TicketRequest(string Subject, string Body);

    private sealed record TicketMessageRequest(string Body);
}
