namespace Bdaey.Api.Catalog;

/// <summary>
/// A category: two levels only, so a shop's menu stays a menu. The parent is nullable for
/// a top-level category, and a category with a parent cannot itself be a parent (checked
/// by the store, and by the composite key so a parent can only be one of this tenant's).
/// </summary>
public class Category
{
    public Guid TenantId { get; set; }

    public Guid Id { get; set; }

    public Guid? ParentId { get; set; }

    public required string NameAr { get; set; }

    public string? NameEn { get; set; }

    public required string Slug { get; set; }

    public int Sort { get; set; }

    public bool IsActive { get; set; }

    public DateTime CreatedAt { get; set; }
}

/// <summary>
/// A product. It is never deleted: it is archived, because an order line has to keep
/// pointing at what was sold. <see cref="Version"/> is the optimistic concurrency token:
/// a PATCH sends the version it read, and a stale one is refused.
/// </summary>
public class Product
{
    public Guid TenantId { get; set; }

    public Guid Id { get; set; }

    public Guid? CategoryId { get; set; }

    public required string NameAr { get; set; }

    public string? NameEn { get; set; }

    public required string Slug { get; set; }

    public string? DescriptionAr { get; set; }

    public string? DescriptionEn { get; set; }

    /// <summary>draft, active or archived. Only an active product is for sale.</summary>
    public required string Status { get; set; }

    public int Version { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }
}

/// <summary>One option of a product, such as colour. At most three per product.</summary>
public class ProductOption
{
    public Guid TenantId { get; set; }

    public Guid Id { get; set; }

    public Guid ProductId { get; set; }

    public required string Name { get; set; }

    public int Sort { get; set; }
}

/// <summary>One value of an option, such as red.</summary>
public class ProductOptionValue
{
    public Guid TenantId { get; set; }

    public Guid Id { get; set; }

    public Guid OptionId { get; set; }

    public required string Value { get; set; }

    public int Sort { get; set; }
}

/// <summary>A sellable variant: one combination of option values, one price, one SKU.</summary>
public class ProductVariant
{
    public Guid TenantId { get; set; }

    public Guid Id { get; set; }

    public Guid ProductId { get; set; }

    public required string Sku { get; set; }

    public string? Barcode { get; set; }

    /// <summary>Money is numeric(12,2), never a float, and never negative.</summary>
    public decimal Price { get; set; }

    public decimal? CompareAtPrice { get; set; }

    public bool IsActive { get; set; }

    public DateTime CreatedAt { get; set; }
}

/// <summary>Which option values a variant is. The combination is unique per product.</summary>
public class VariantOptionValue
{
    public Guid TenantId { get; set; }

    public Guid VariantId { get; set; }

    public Guid OptionValueId { get; set; }
}

/// <summary>
/// What a variant cost. A separate table on purpose: a read that builds a product list has
/// no reason to join it, and the cost is the one number a cashier must never see.
/// </summary>
public class VariantCost
{
    public Guid TenantId { get; set; }

    public Guid VariantId { get; set; }

    public decimal Cost { get; set; }
}

/// <summary>An image of a product: the object key, its size, and what it measured.</summary>
public class ProductImage
{
    public Guid TenantId { get; set; }

    public Guid Id { get; set; }

    public Guid ProductId { get; set; }

    /// <summary>Server-generated: t/{tenantId}/{productId}/{imageId}.{ext}. Never a client path.</summary>
    public required string ObjectKey { get; set; }

    public int Sort { get; set; }

    /// <summary>Recorded for usage billing.</summary>
    public long Bytes { get; set; }

    public int Width { get; set; }

    public int Height { get; set; }

    public DateTime CreatedAt { get; set; }
}

/// <summary>One import attempt: what it did, and every row that failed and why.</summary>
public class ImportJob
{
    public Guid TenantId { get; set; }

    public Guid Id { get; set; }

    /// <summary>dry_run, applied or failed.</summary>
    public required string Status { get; set; }

    public int Rows { get; set; }

    /// <summary>Per-row errors as jsonb: [{"row": 3, "error": "..."}].</summary>
    public required string Errors { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTime CreatedAt { get; set; }
}
