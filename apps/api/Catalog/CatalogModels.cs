namespace Bdaey.Api.Catalog;

/// <summary>A category as the API returns it, with its children (two levels only).</summary>
public sealed record CategoryRecord(
    Guid Id,
    Guid? ParentId,
    string NameAr,
    string? NameEn,
    string Slug,
    int Sort,
    bool IsActive,
    List<CategoryRecord> Children);

/// <summary>What a caller sends to create or change a category.</summary>
public sealed record CategoryInput(
    string? NameAr,
    string? NameEn,
    string? Slug,
    Guid? ParentId,
    int? Sort,
    bool? IsActive);

/// <summary>One option value.</summary>
public sealed record OptionValueRecord(Guid Id, string Value, int Sort);

/// <summary>One option and its values.</summary>
public sealed record OptionRecord(Guid Id, string Name, int Sort, List<OptionValueRecord> Values);

/// <summary>An option as a caller sends it: the values are the whole set.</summary>
public sealed record OptionInput(string? Name, List<string>? Values);

/// <summary>A variant, with its cost only when the caller holds catalog:cost.</summary>
public sealed record VariantRecord(
    Guid Id,
    Guid ProductId,
    string Sku,
    string? Barcode,
    decimal Price,
    decimal? CompareAtPrice,
    bool IsActive,
    List<Guid> OptionValueIds,
    decimal? Cost);

/// <summary>
/// One option choice of a variant, by position: which option of the product, and which
/// of that option's values. Positions rather than ids, because a create brings its own
/// options and their ids do not exist yet.
/// </summary>
public sealed record VariantSelection(int? Option, int? Value);

/// <summary>A variant as a caller sends it. <see cref="Cost"/> is only applied with catalog:cost.</summary>
public sealed record VariantInput(
    Guid? Id,
    string? Sku,
    string? Barcode,
    decimal? Price,
    decimal? CompareAtPrice,
    bool? IsActive,
    List<Guid>? OptionValueIds,
    List<VariantSelection>? Selection,
    decimal? Cost);

/// <summary>An image as the API returns it: a URL the storefront can use, and its size.</summary>
public sealed record ImageRecord(Guid Id, string ObjectKey, string Url, int Sort, long Bytes, int Width, int Height);

/// <summary>A product in a list: enough to show a row, no options and no cost.</summary>
public sealed record ProductListItem(
    Guid Id,
    Guid? CategoryId,
    string NameAr,
    string? NameEn,
    string Slug,
    string Status,
    int Version,
    int VariantCount,
    decimal? MinPrice,
    decimal? MaxPrice,
    DateTime UpdatedAt);

/// <summary>One page of products, and the cursor for the next one.</summary>
public sealed record ProductPage(List<ProductListItem> Items, string? NextCursor);

/// <summary>A whole product: options, variants, images.</summary>
public sealed record ProductRecord(
    Guid Id,
    Guid? CategoryId,
    string NameAr,
    string? NameEn,
    string Slug,
    string? DescriptionAr,
    string? DescriptionEn,
    string Status,
    int Version,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    List<OptionRecord> Options,
    List<VariantRecord> Variants,
    List<ImageRecord> Images);

/// <summary>A product as a caller sends it, with its options and variants.</summary>
public sealed record ProductInput(
    string? NameAr,
    string? NameEn,
    string? Slug,
    string? DescriptionAr,
    string? DescriptionEn,
    string? Status,
    Guid? CategoryId,
    List<OptionInput>? Options,
    List<VariantInput>? Variants,
    int? Version);

/// <summary>How a catalog write ended.</summary>
public enum CatalogWriteOutcome
{
    Ok,
    NotFound,
    Conflict,
    Rejected,
}

/// <summary>The result of a catalog write, with the reason when it was refused.</summary>
public sealed record CatalogWriteResult<T>(CatalogWriteOutcome Outcome, T? Value, string? Message)
{
    public static CatalogWriteResult<T> Ok(T value) => new(CatalogWriteOutcome.Ok, value, null);

    public static CatalogWriteResult<T> NotFound(string message) => new(CatalogWriteOutcome.NotFound, default, message);

    public static CatalogWriteResult<T> Conflict(string message) => new(CatalogWriteOutcome.Conflict, default, message);

    public static CatalogWriteResult<T> Rejected(string message) => new(CatalogWriteOutcome.Rejected, default, message);
}
