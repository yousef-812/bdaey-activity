using System.Security.Claims;
using System.Text.Json;
using Bdaey.Api.Catalog;

namespace Bdaey.Api.Storefront;

/// <summary>
/// The shop's own pictures over HTTP: one file in, its key and its URL out. The dashboard uploads
/// the picture here and saves the returned key on the hero block or the editorial one, so the
/// storefront never builds a path out of a name it guessed.
/// </summary>
public static class StoreAssetEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static async Task<IResult> UploadAsync(
        HttpContext context,
        StoreAssetStore store,
        IFormFile? file,
        CancellationToken cancellationToken)
    {
        if (file is null)
        {
            return Results.BadRequest(new { error = "a file is required" });
        }

        // One byte over the limit is enough to know it is too big; the rest is never read.
        var limit = CatalogRules.MaxImageBytes;
        byte[] content;
        await using (var stream = file.OpenReadStream())
        {
            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(chunk, cancellationToken)) > 0)
            {
                if (buffer.Length + read > limit)
                {
                    return Results.BadRequest(new
                    {
                        error = $"an image must be at most {limit / (1024 * 1024)} MB",
                    });
                }

                buffer.Write(chunk, 0, read);
            }

            content = buffer.ToArray();
        }

        var actorUserId = Guid.Parse(context.User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? throw new InvalidOperationException("The authenticated principal has no user id."));

        var result = await store.AddAsync(content, actorUserId, cancellationToken);
        return result.Outcome switch
        {
            CatalogWriteOutcome.Ok => Results.Json(result.Value, Json,
                statusCode: StatusCodes.Status201Created),
            _ => Results.BadRequest(new { error = result.Message }),
        };
    }
}
