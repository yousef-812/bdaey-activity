using System.Text.Json;
using Bdaey.Api.Storefront;

namespace Bdaey.Api.Pages;

/// <summary>
/// The builder's side of a page: read the tree, replace it. Both sit behind the store
/// permission, like every other storefront setting, and both are audited.
/// </summary>
public static class PageEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static Task<IResult> GetAsync(string page, PageNodeStore store, CancellationToken ct) =>
        ReadAsync(page, store, ct);

    public static async Task<IResult> PutAsync(
        HttpContext context,
        string page,
        PageNodeStore store,
        JsonElement request,
        CancellationToken ct)
    {
        // Bound here rather than by the framework so a body that breaks the shape is a 400 with
        // the reason in it, instead of a 500 from the serializer.
        List<PageNodeInput>? nodes;
        try
        {
            nodes = request.Deserialize<List<PageNodeInput>>(Json);
        }
        catch (JsonException error)
        {
            return Results.BadRequest(new { error = error.Message });
        }

        if (nodes is null)
        {
            return Results.BadRequest(new { error = "a list of nodes is required" });
        }

        var actor = Guid.Parse(
            context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
            ?? throw new InvalidOperationException("The authenticated principal has no user id."));

        return Respond(await store.ReplaceAsync(page, nodes, actor, ct));
    }

    private static async Task<IResult> ReadAsync(string page, PageNodeStore store, CancellationToken ct) =>
        Results.Json(await store.ReadAsync(page, ct), Json);

    private static IResult Respond<T>(StoreResult<T> result) =>
        result.Outcome switch
        {
            StoreOutcome.Ok => Results.Json(result.Value, Json),
            StoreOutcome.NotFound => Results.NotFound(new { error = result.Message }),
            StoreOutcome.Conflict => Results.Conflict(new { error = result.Message }),
            StoreOutcome.Unavailable => Results.Conflict(new { error = result.Message }),
            _ => Results.BadRequest(new { error = result.Message }),
        };
}
