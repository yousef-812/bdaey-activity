using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using Bdaey.Api.Identity;

namespace Bdaey.Api.Catalog;

/// <summary>
/// The catalog surface: categories, products, variants, images and the CSV import.
///
/// Every read needs catalog:read, every write catalog:manage, and the cost needs
/// catalog:cost on top: a cashier reading a product gets the product without it. The
/// serializer omits nulls, so the cost key is not merely null for them, it is absent.
/// </summary>
public static class CatalogEndpoints
{
    public const string CategoriesPath = "/api/categories";

    public const string ProductsPath = "/api/products";

    public const string VariantsPath = "/api/variants";

    public const string ImportPath = "/api/import";

    /// <summary>Camel case, and no nulls: a field a caller may not see is not sent at all.</summary>
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static IEndpointRouteBuilder MapCatalogEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var categories = endpoints.MapGroup(CategoriesPath);

        categories.MapGet(string.Empty, ListCategoriesAsync)
            .RequireAuthorization(Permissions.CatalogRead);

        categories.MapPost(string.Empty, CreateCategoryAsync)
            .RequireAuthorization(Permissions.CatalogManage);

        categories.MapPatch("/{id:guid}", UpdateCategoryAsync)
            .RequireAuthorization(Permissions.CatalogManage);

        var products = endpoints.MapGroup(ProductsPath);

        products.MapGet(string.Empty, ListProductsAsync)
            .RequireAuthorization(Permissions.CatalogRead);

        products.MapPost(string.Empty, CreateProductAsync)
            .RequireAuthorization(Permissions.CatalogManage);

        products.MapGet("/{id:guid}", GetProductAsync)
            .RequireAuthorization(Permissions.CatalogRead);

        products.MapPatch("/{id:guid}", UpdateProductAsync)
            .RequireAuthorization(Permissions.CatalogManage);

        products.MapPost("/{id:guid}/images", AddImageAsync)
            .RequireAuthorization(Permissions.CatalogManage)
            .DisableAntiforgery();

        products.MapDelete("/{id:guid}/images/{imageId:guid}", RemoveImageAsync)
            .RequireAuthorization(Permissions.CatalogManage);

        var variants = endpoints.MapGroup(VariantsPath);

        variants.MapGet("/by-barcode/{code}", GetVariantByBarcodeAsync)
            .RequireAuthorization(Permissions.CatalogRead);

        variants.MapGet("/{id:guid}", GetVariantAsync)
            .RequireAuthorization(Permissions.CatalogRead);

        variants.MapPatch("/{id:guid}", UpdateVariantAsync)
            .RequireAuthorization(Permissions.CatalogManage);

        var import = endpoints.MapGroup(ImportPath);

        import.MapGet("/template", Template)
            .RequireAuthorization(Permissions.CatalogManage);

        import.MapPost("/products", ImportProductsAsync)
            .RequireAuthorization(Permissions.CatalogManage)
            .DisableAntiforgery();

        // Images are not the tenant API: no session, no tenant lookup, no database. The key
        // is the whole access rule, and the key is unguessable and server generated.
        endpoints.MapGet(ImageUrl.Path + "/{*key}", ServeImageAsync)
            .AllowAnonymous();

        return endpoints;
    }

    private static async Task<IResult> ListCategoriesAsync(CategoryStore store, CancellationToken cancellationToken) =>
        Results.Json(await store.ListAsync(cancellationToken), Json);

    private static async Task<IResult> CreateCategoryAsync(
        CategoryStore store,
        CategoryInput request,
        CancellationToken cancellationToken)
    {
        var result = await store.CreateAsync(request, cancellationToken);
        return result.Outcome switch
        {
            CatalogWriteOutcome.Ok => Results.Json(result.Value, Json, statusCode: StatusCodes.Status201Created),
            CatalogWriteOutcome.Conflict => Results.Conflict(new { error = result.Message }),
            _ => Results.BadRequest(new { error = result.Message }),
        };
    }

    private static async Task<IResult> UpdateCategoryAsync(
        Guid id,
        CategoryStore store,
        CategoryInput request,
        CancellationToken cancellationToken)
    {
        var result = await store.UpdateAsync(id, request, cancellationToken);
        return result.Outcome switch
        {
            CatalogWriteOutcome.Ok => Results.Json(result.Value, Json),
            CatalogWriteOutcome.NotFound => Results.NotFound(new { error = result.Message }),
            CatalogWriteOutcome.Conflict => Results.Conflict(new { error = result.Message }),
            _ => Results.BadRequest(new { error = result.Message }),
        };
    }

    private static async Task<IResult> ListProductsAsync(
        ProductStore store,
        string? q,
        string? category,
        string? status,
        string? cursor,
        int? limit,
        CancellationToken cancellationToken)
    {
        if (status is not null && !ProductStatus.IsValid(status))
        {
            return Results.BadRequest(new { error = $"status must be one of: {string.Join(", ", ProductStatus.All)}" });
        }

        var page = await store.ListAsync(
            q, category, status, cursor, limit ?? CatalogRules.DefaultPageSize, cancellationToken);
        return Results.Json(page, Json);
    }

    private static async Task<IResult> CreateProductAsync(
        HttpContext context,
        ProductStore store,
        ProductInput request,
        CancellationToken cancellationToken)
    {
        var result = await store.CreateAsync(
            request, CurrentUserId(context), CanSeeCost(context), cancellationToken);

        return result.Outcome switch
        {
            CatalogWriteOutcome.Ok => Results.Json(result.Value, Json, statusCode: StatusCodes.Status201Created),
            CatalogWriteOutcome.Conflict => Results.Conflict(new { error = result.Message }),
            _ => Results.BadRequest(new { error = result.Message }),
        };
    }

    private static async Task<IResult> GetProductAsync(
        Guid id,
        HttpContext context,
        ProductStore store,
        CancellationToken cancellationToken)
    {
        var product = await store.GetAsync(id, CanSeeCost(context), cancellationToken);
        return product is null
            ? Results.NotFound(new { error = "no such product" })
            : Results.Json(product, Json);
    }

    private static async Task<IResult> UpdateProductAsync(
        Guid id,
        HttpContext context,
        ProductStore store,
        ProductInput request,
        CancellationToken cancellationToken)
    {
        var result = await store.UpdateAsync(
            id, request, CurrentUserId(context), CanSeeCost(context), cancellationToken);

        return result.Outcome switch
        {
            CatalogWriteOutcome.Ok => Results.Json(result.Value, Json),
            CatalogWriteOutcome.NotFound => Results.NotFound(new { error = result.Message }),
            CatalogWriteOutcome.Conflict => Results.Conflict(new { error = result.Message }),
            _ => Results.BadRequest(new { error = result.Message }),
        };
    }

    private static async Task<IResult> GetVariantAsync(
        Guid id,
        HttpContext context,
        ProductStore store,
        CancellationToken cancellationToken)
    {
        var result = await store.GetVariantAsync(id, CanSeeCost(context), cancellationToken);
        return result.Outcome switch
        {
            CatalogWriteOutcome.Ok => Results.Json(result.Value, Json),
            CatalogWriteOutcome.NotFound => Results.NotFound(new { error = result.Message }),
            _ => Results.BadRequest(new { error = result.Message }),
        };
    }

    private static async Task<IResult> GetVariantByBarcodeAsync(
        string code,
        HttpContext context,
        ProductStore store,
        CancellationToken cancellationToken)
    {
        var barcode = CatalogRules.Trimmed(code);
        if (barcode is null || barcode.Length > CatalogRules.MaxBarcodeLength)
        {
            return Results.BadRequest(new { error = "a barcode is required" });
        }

        var result = await store.GetVariantByBarcodeAsync(barcode, CanSeeCost(context), cancellationToken);
        return result.Outcome switch
        {
            CatalogWriteOutcome.Ok => Results.Json(result.Value, Json),
            CatalogWriteOutcome.NotFound => Results.NotFound(new { error = result.Message }),
            _ => Results.BadRequest(new { error = result.Message }),
        };
    }

    private static async Task<IResult> UpdateVariantAsync(
        Guid id,
        HttpContext context,
        ProductStore store,
        VariantPatch request,
        CancellationToken cancellationToken)
    {
        var input = new VariantInput(
            id, request.Sku, request.Barcode, request.Price, request.CompareAtPrice,
            request.IsActive, request.OptionValueIds, null, request.Cost);

        var result = await store.UpdateVariantAsync(
            id, input, request.Version, CurrentUserId(context), CanSeeCost(context), cancellationToken);

        return result.Outcome switch
        {
            CatalogWriteOutcome.Ok => Results.Json(result.Value, Json),
            CatalogWriteOutcome.NotFound => Results.NotFound(new { error = result.Message }),
            CatalogWriteOutcome.Conflict => Results.Conflict(new { error = result.Message }),
            _ => Results.BadRequest(new { error = result.Message }),
        };
    }

    private static async Task<IResult> AddImageAsync(
        Guid id,
        HttpContext context,
        ImageStore store,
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

        var result = await store.AddAsync(id, content, CurrentUserId(context), cancellationToken);
        return result.Outcome switch
        {
            CatalogWriteOutcome.Ok => Results.Json(result.Value, Json, statusCode: StatusCodes.Status201Created),
            CatalogWriteOutcome.NotFound => Results.NotFound(new { error = result.Message }),
            _ => Results.BadRequest(new { error = result.Message }),
        };
    }

    private static async Task<IResult> RemoveImageAsync(
        Guid id,
        Guid imageId,
        HttpContext context,
        ImageStore store,
        CancellationToken cancellationToken)
    {
        var result = await store.RemoveAsync(id, imageId, CurrentUserId(context), cancellationToken);
        return result.Outcome switch
        {
            CatalogWriteOutcome.Ok => Results.NoContent(),
            CatalogWriteOutcome.NotFound => Results.NotFound(new { error = result.Message }),
            _ => Results.BadRequest(new { error = result.Message }),
        };
    }

    private static IResult Template()
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(ProductImporter.Template());
        return Results.File(bytes, "text/csv; charset=utf-8", "products-template.csv");
    }

    private static async Task<IResult> ImportProductsAsync(
        HttpContext context,
        ProductImporter importer,
        IFormFile? file,
        bool? dryRun,
        CancellationToken cancellationToken)
    {
        if (file is null)
        {
            return Results.BadRequest(new { error = "a CSV file is required" });
        }

        byte[] content;
        await using (var stream = file.OpenReadStream())
        {
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, cancellationToken);
            content = buffer.ToArray();
        }

        var result = await importer.ImportAsync(
            content, dryRun ?? false, CurrentUserId(context), CanSeeCost(context), cancellationToken);

        return result.Outcome switch
        {
            CatalogWriteOutcome.Ok => Results.Json(result.Value, Json),
            CatalogWriteOutcome.NotFound => Results.NotFound(new { error = result.Message }),
            _ => Results.BadRequest(new { error = result.Message }),
        };
    }

    /// <summary>
    /// An image, straight from the object store. No tenant, no session, no row: the key is
    /// the address, and it cannot be anything but one the catalog generated.
    /// </summary>
    private static async Task<IResult> ServeImageAsync(
        string key,
        IObjectStorage storage,
        R2Options objectStore,
        CancellationToken cancellationToken)
    {
        if (!ImageKey.IsValid(key) && !StoreAssetKey.IsValid(key))
        {
            return Results.NotFound();
        }

        // With a public bucket the bytes come from there: the URL is stable for the life of
        // the image, a cache can keep it, and the response carries no credential. The API
        // keeps the path so nothing that stored an image URL has to change, and it still
        // serves the bytes itself when no public host is configured (development).
        if (!string.IsNullOrWhiteSpace(objectStore.PublicBaseUrl))
        {
            return Results.Redirect($"{objectStore.PublicBaseUrl.TrimEnd('/')}/{key}");
        }

        var stored = await storage.GetAsync(key, cancellationToken);
        if (stored is null)
        {
            return Results.NotFound();
        }

        // The key never changes for an image, so the bytes never do either.
        return Results.File(stored.Content, stored.ContentType, enableRangeProcessing: false);
    }

    private static bool CanSeeCost(HttpContext context) =>
        RolePermissions.Allows(context.User.FindFirst(ClaimTypes.Role)?.Value, Permissions.CatalogCost);

    private static Guid CurrentUserId(HttpContext context) =>
        Guid.Parse(context.User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? throw new InvalidOperationException("The authenticated principal has no user id."));

    /// <summary>What a caller sends to change one variant.</summary>
    private sealed record VariantPatch(
        string? Sku,
        string? Barcode,
        decimal? Price,
        decimal? CompareAtPrice,
        bool? IsActive,
        List<Guid>? OptionValueIds,
        decimal? Cost,
        int? Version);
}
