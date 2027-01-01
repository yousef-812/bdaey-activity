using System.Security.Claims;
using Bdaey.Api.Identity;

namespace Bdaey.Api.Leaving;

/// <summary>
/// The shop's own leaving screen: download what it owns, and tell us it wants the shop deleted.
///
/// Owner only, like the rest of a shop's account, and the tenant is the one the host resolved -
/// no route and no body carries a tenant id. Both routes stay reachable while the shop is
/// read-only or suspended: a shop that has stopped paying, or that we stopped, is exactly a shop
/// that may want to take its data and go, and refusing it the exit would be a trap.
///
/// Nothing here deletes a shop. The request is recorded and shown to the platform, and the
/// deletion itself is done by hand, later, by the person who reads it.
/// </summary>
public static class LeavingEndpoints
{
    public const string ExportPath = "/api/account/export";

    public const string DeletionRequestPath = "/api/account/deletion-request";

    public static IEndpointRouteBuilder MapLeavingEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var account = endpoints.MapGroup("/api/account").RequireAuthorization(Permissions.AccountRead);

        account.MapGet("/export", ExportAsync);
        account.MapGet("/deletion-request", CurrentAsync);
        account.MapPost("/deletion-request", RequestAsync);

        return endpoints;
    }

    /// <summary>
    /// The platform's list of shops that asked to leave: who, in what state, and when they
    /// asked. It answers on the platform host, inside the second-factor group.
    /// </summary>
    public static async Task<IResult> ListPendingAsync(
        LeavingStore store, int? limit, int? offset, CancellationToken cancellationToken)
    {
        var pageSize = Math.Clamp(limit ?? 50, 1, 200);
        var skip = Math.Max(offset ?? 0, 0);
        return Results.Ok(await store.ListPendingAsync(pageSize, skip, cancellationToken));
    }

    /// <summary>The shop's data as a file it keeps: JSON, one object per table.</summary>
    private static async Task<IResult> ExportAsync(LeavingStore store, CancellationToken cancellationToken)
    {
        byte[] document;
        try
        {
            document = await store.ExportAsync(cancellationToken);
        }
        catch (Exception exception)
        {
            return Results.Problem(exception.ToString(), statusCode: 500);
        }

        var name = $"bdaey-shop-data-{DateTime.UtcNow:yyyy-MM-dd}.json";

        return Results.File(document, "application/json", name);
    }

    private static async Task<IResult> CurrentAsync(LeavingStore store, CancellationToken cancellationToken)
    {
        var current = await store.CurrentAsync(cancellationToken);
        return Results.Ok(new { request = current });
    }

    /// <summary>
    /// Records the request. Asking twice is one request: the second answer is the one already
    /// there, so a person who clicks twice is not two conversations for the platform.
    /// </summary>
    private static async Task<IResult> RequestAsync(
        HttpContext context,
        LeavingStore store,
        LeavingRequest request,
        CancellationToken cancellationToken)
    {
        var userId = Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
            ? id
            : (Guid?)null;

        try
        {
            var recorded = await store.RequestAsync(userId, request.Reason, cancellationToken);
            return Results.Ok(new { request = recorded });
        }
        catch (Exception exception)
        {
            return Results.Problem(exception.ToString(), statusCode: 500);
        }
    }

    /// <summary>What the shop's screen posts: why they are leaving, if they want to say.</summary>
    public sealed record LeavingRequest(string? Reason);
}
