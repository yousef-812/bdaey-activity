using System.Text.Json;

namespace Bdaey.Api.Storefront;

// ---- what a guest may see ----
// These types are the storefront's whole contract with the public, and they are separate
// from the staff ones on purpose: nothing here can carry a cost, a raw stock number or a
// draft product, because the type has no field for it.

/// <summary>The shop, as a guest sees it.</summary>
public sealed record StoreProfileView(
    string Name,
    string? LogoKey,
    JsonElement Colors,
    string? Whatsapp,
    string? PaymentInstructions,
    string? ReturnPolicy,
    bool PickupEnabled,

    /// <summary>
    /// The colours the storefront renders, computed from <paramref name="Colors"/>: the stored
    /// document is the owner's picks, and this is the corrected set. See StorePalette for what is
    /// derived and why the two are not the same.
    /// </summary>
    StorePaletteView Palette,

    /// <summary>
    /// The parts of the shop's face that are not a colour: announcement, hero, editorial, trust,
    /// social and the delivery line. Every block is optional, and a shop that sets none of them
    /// still gets a page that works.
    /// </summary>
    StoreFaceView Face);

/// <summary>One product on a shelf: enough to show, nothing that is the shop's business.</summary>
public sealed record StoreProductView(
    Guid Id,
    string Slug,
    string NameAr,
    string? NameEn,
    decimal Price,
    decimal? CompareAtPrice,
    bool Available,
    string? ImageUrl,
    /// <summary>The second photograph, shown while a pointer rests on the card.</summary>
    string? HoverImageUrl = null,
    /// <summary>One line of description, for the card.</summary>
    string? Description = null,
    /// <summary>The values of the product's first option, drawn as circles on the card.</summary>
    List<string>? OptionValues = null);

/// <summary>One block of the home page.</summary>
public sealed record StoreSectionView(string Kind, string? Title, List<StoreProductView> Products);

/// <summary>The whole home page.</summary>
public sealed record StoreHomeView(StoreProfileView Profile, List<StoreSectionView> Sections);

/// <summary>One page of storefront products.</summary>
public sealed record StorePage(List<StoreProductView> Items, string? NextCursor);

/// <summary>A product as its own page shows it: variants, images, options, no cost.</summary>
public sealed record StoreProductDetail(
    Guid Id,
    string Slug,
    string NameAr,
    string NameEn,
    string DescriptionAr,
    string? DescriptionEn,
    List<StoreVariantView> Variants,
    List<string> Images,
    List<StoreOptionView> Options,
    /// <summary>The category the product belongs to, so its page can offer its own neighbours.</summary>
    Guid? CategoryId = null);

/// <summary>One buyable variant on the storefront.</summary>
public sealed record StoreVariantView(Guid Id, string Sku, decimal Price, decimal? CompareAtPrice, bool Available, List<string> Values);

/// <summary>One option and its values, for the picker.</summary>
public sealed record StoreOptionView(string Name, List<string> Values);

/// <summary>A category a guest can browse.</summary>
public sealed record StoreCategoryView(Guid Id, Guid? ParentId, string NameAr, string? NameEn, string Slug, int Sort, string? ImageUrl = null);

/// <summary>What delivery costs to one governorate.</summary>
public sealed record StoreZoneView(string Governorate, decimal Fee);

/// <summary>
/// One delivery zone as the shop's own staff reads it. The guest list carries only the zones a
/// customer may order to, so a governorate the owner switched off would vanish with no way to
/// find it again; this shape carries the id and the state so the staff list can show it and
/// bring it back.
/// </summary>
public sealed record StaffZoneView(Guid Id, string Governorate, decimal Fee, bool IsActive);

/// <summary>One line a guest sends: an id and a quantity, and nothing that sets a price.</summary>
public sealed record CartLineInput(Guid? VariantId, int? Quantity);

/// <summary>What a guest sends to ask for a quote or place an order.</summary>
public sealed record StoreOrderInput(
    List<CartLineInput>? Items,
    string? Fulfilment,
    string? Governorate,
    JsonElement? Address,
    string? Phone,
    string? Name,
    string? PaymentMethod,
    string? Note,
    string? IdempotencyKey,
    string? PickupBranchNote);

/// <summary>What a quote answers: the server's own arithmetic, line by line.</summary>
public sealed record CartQuoteView(
    List<CartQuoteLine> Lines,
    decimal Subtotal,
    decimal ShippingFee,
    decimal Discount,
    decimal Total,
    bool Available);

/// <summary>One quoted line.</summary>
public sealed record CartQuoteLine(Guid VariantId, string Name, decimal UnitPrice, int Quantity, decimal LineTotal, bool Available);

/// <summary>What a guest gets back when the order is placed.</summary>
public sealed record StoreOrderView(
    string Number,
    string Status,
    decimal Subtotal,
    decimal ShippingFee,
    decimal Discount,
    decimal Total,
    string PaymentMethod,
    string PaymentStatus,
    string Fulfilment,
    string? TrackingToken,
    DateTime? ExpiresAt);

/// <summary>What a guest sends to look an order up: the number and the secret token.</summary>
public sealed record OrderTrackInput(string? Number, string? Token);

/// <summary>An order as its owner can see it, with no customer identity beyond their own.</summary>
public sealed record TrackedOrderView(
    string Number,
    string Status,
    string PaymentStatus,
    string Fulfilment,
    List<TrackedOrderLine> Items,
    decimal Total,
    DateTime CreatedAt);

/// <summary>One line of a tracked order.</summary>
public sealed record TrackedOrderLine(string Name, int Quantity, decimal UnitPrice);

// ---- what staff see ----

/// <summary>An order in the staff list.</summary>
public sealed record OrderListItem(
    Guid Id,
    string Number,
    string Status,
    string PaymentStatus,
    string Fulfilment,
    string Phone,
    string? CustomerName,
    decimal Total,
    DateTime CreatedAt);

/// <summary>One page of orders.</summary>
public sealed record OrderPage(List<OrderListItem> Items, string? NextCursor);

/// <summary>An order in full, for the person processing it.</summary>
public sealed record OrderDetail(
    Guid Id,
    string Number,
    string Status,
    string PaymentStatus,
    string PaymentMethod,
    string Fulfilment,
    JsonElement? Address,
    string Phone,
    string? CustomerName,
    List<OrderItemView> Items,
    decimal Subtotal,
    decimal ShippingFee,
    decimal Discount,
    decimal Total,
    DateTime CreatedAt,
    DateTime? ExpiresAt,
    List<OrderEventView> Events);

/// <summary>One line of an order.</summary>
public sealed record OrderItemView(Guid VariantId, string Name, decimal UnitPrice, int Quantity, decimal LineTotal);

/// <summary>One thing that happened to an order.</summary>
public sealed record OrderEventView(string Kind, string? Note, Guid? ActorUserId, DateTime CreatedAt);

// ---- settings a shop edits ----

/// <summary>What a shop sends to change its face.</summary>
public sealed record StoreProfileInput(
    string? Name,
    string? LogoKey,
    JsonElement? Colors,
    string? Whatsapp,
    string? PaymentInstructions,
    string? ReturnPolicy,
    bool? PickupEnabled);

/// <summary>One home section as a shop sends it.</summary>
public sealed record HomeSectionInput(
    Guid? Id,
    string? Kind,
    string? Source,
    string? Title,
    int? Sort,
    JsonElement? Config,
    List<Guid>? ProductIds);

/// <summary>One shipping zone as a shop sends it.</summary>
public sealed record ShippingZoneInput(Guid? Id, string? Governorate, decimal? Fee, bool? IsActive);

/// <summary>One blocked phone.</summary>
public sealed record BlockedPhoneInput(string? Phone, string? Reason);

/// <summary>How a storefront write ended.</summary>
public enum StoreOutcome
{
    Ok,
    NotFound,
    Conflict,
    Rejected,

    /// <summary>Not enough stock, or the shop is closed to this phone.</summary>
    Unavailable,
}

/// <summary>The result of a storefront write.</summary>
public sealed record StoreResult<T>(StoreOutcome Outcome, T? Value, string? Message)
{
    public static StoreResult<T> Ok(T value) => new(StoreOutcome.Ok, value, null);

    public static StoreResult<T> NotFound(string message) => new(StoreOutcome.NotFound, default, message);

    public static StoreResult<T> Conflict(string message) => new(StoreOutcome.Conflict, default, message);

    public static StoreResult<T> Rejected(string message) => new(StoreOutcome.Rejected, default, message);

    public static StoreResult<T> Unavailable(string message) => new(StoreOutcome.Unavailable, default, message);
}
