namespace Bdaey.Api.Storefront;

/// <summary>
/// The shop's face: what a guest sees before anything else. One row per tenant, created on
/// first read if it is missing, so a new shop has a storefront the moment it has a tenant.
/// </summary>
public class StoreProfile
{
    public Guid TenantId { get; set; }

    public required string Name { get; set; }

    public string? LogoKey { get; set; }

    /// <summary>The shop's colours, as jsonb: {"primary": "#0f766e", ...}. Never trusted as CSS.</summary>
    public required string Colors { get; set; }

    public string? Whatsapp { get; set; }

    public string? PaymentInstructions { get; set; }

    public string? ReturnPolicy { get; set; }

    public bool PickupEnabled { get; set; }

    public DateTime UpdatedAt { get; set; }
}

/// <summary>One block of the home page.</summary>
public class HomeSection
{
    public Guid TenantId { get; set; }

    public Guid Id { get; set; }

    /// <summary>horizontal or grid: how the storefront lays the products out.</summary>
    public required string Kind { get; set; }

    /// <summary>manual, best_sellers or category: where the products come from.</summary>
    public required string Source { get; set; }

    public string? Title { get; set; }

    public int Sort { get; set; }

    /// <summary>Source-specific settings as jsonb, such as the category id.</summary>
    public required string Config { get; set; }

    public DateTime CreatedAt { get; set; }
}

/// <summary>One product in a manual section, in order.</summary>
public class HomeSectionItem
{
    public Guid TenantId { get; set; }

    public Guid SectionId { get; set; }

    public Guid ProductId { get; set; }

    public int Sort { get; set; }
}

/// <summary>What delivery costs in one governorate.</summary>
public class ShippingZone
{
    public Guid TenantId { get; set; }

    public Guid Id { get; set; }

    public required string Governorate { get; set; }

    public decimal Fee { get; set; }

    public bool IsActive { get; set; }
}

/// <summary>A guest who ordered. The phone is the identity: one row per phone per shop.</summary>
public class Customer
{
    public Guid TenantId { get; set; }

    public Guid Id { get; set; }

    /// <summary>Normalised to 01xxxxxxxxx. Unique per tenant.</summary>
    public required string Phone { get; set; }

    public string? Name { get; set; }

    public DateTime CreatedAt { get; set; }
}

/// <summary>A phone that may not order. Checked before anything else is written.</summary>
public class BlockedPhone
{
    public Guid TenantId { get; set; }

    public required string Phone { get; set; }

    public string? Reason { get; set; }

    public DateTime CreatedAt { get; set; }
}

/// <summary>
/// An order. Every money column is computed by the server from the catalog at the moment of
/// the order, and the item rows keep the name and price they were sold at, so a later price
/// change cannot rewrite history.
/// </summary>
public class Order
{
    public Guid TenantId { get; set; }

    public Guid Id { get; set; }

    /// <summary>The number a person quotes, unique per tenant.</summary>
    public required string Number { get; set; }

    public Guid CustomerId { get; set; }

    /// <summary>pending, confirmed, shipped, delivered, returned or cancelled.</summary>
    public required string Status { get; set; }

    /// <summary>delivery or pickup.</summary>
    public required string Fulfilment { get; set; }

    /// <summary>The delivery address as jsonb, or null for pickup.</summary>
    public string? Address { get; set; }

    public decimal Subtotal { get; set; }

    public decimal ShippingFee { get; set; }

    public decimal Discount { get; set; }

    public decimal Total { get; set; }

    /// <summary>cod or transfer.</summary>
    public required string PaymentMethod { get; set; }

    /// <summary>unpaid, paid or refunded.</summary>
    public required string PaymentStatus { get; set; }

    /// <summary>SHA-256 of the tracking token: the number alone is not enough to see an order.</summary>
    public required string TrackingHash { get; set; }

    /// <summary>What the client sent to make a retry land on the same order.</summary>
    public string? IdempotencyKey { get; set; }

    /// <summary>When an unpaid transfer order stops holding its stock.</summary>
    public DateTime? ExpiresAt { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }
}

/// <summary>One line of an order, with the name and price as sold.</summary>
public class OrderItem
{
    public Guid TenantId { get; set; }

    public Guid Id { get; set; }

    public Guid OrderId { get; set; }

    public Guid VariantId { get; set; }

    public required string NameSnapshot { get; set; }

    public decimal UnitPrice { get; set; }

    public int Quantity { get; set; }
}

/// <summary>
/// What happened to an order, append only: the app role can read and insert, never change.
/// </summary>
public class OrderEvent
{
    public Guid TenantId { get; set; }

    public long Id { get; set; }

    public Guid OrderId { get; set; }

    public required string Kind { get; set; }

    public string? Note { get; set; }

    public Guid? ActorUserId { get; set; }

    public DateTime CreatedAt { get; set; }
}

/// <summary>A per-tenant counter, used for order numbers.</summary>
public class TenantCounter
{
    public Guid TenantId { get; set; }

    public required string Name { get; set; }

    public long Value { get; set; }
}
