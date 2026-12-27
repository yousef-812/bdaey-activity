namespace Bdaey.Api.Storefront;

/// <summary>
/// The storefront's permissions.
///
/// - orders.read: every role. A cashier has to see what is waiting.
/// - orders.manage: the owner and the cashier, because confirming and shipping an order is
///   the counter's work, not an administrative act.
/// - store.manage: the owner only. The shop's face, its delivery fees and its blocklist are
///   settings, and settings are the owner's.
/// </summary>
public static class StorefrontPermissions
{
    public const string OrdersRead = "orders:read";

    public const string OrdersManage = "orders:manage";

    public const string StoreManage = "store:manage";
}

/// <summary>The states an order moves through, and the only moves allowed.</summary>
public static class OrderStatus
{
    public const string Pending = "pending";

    public const string Confirmed = "confirmed";

    public const string Shipped = "shipped";

    public const string Delivered = "delivered";

    public const string Returned = "returned";

    public const string Cancelled = "cancelled";

    /// <summary>Still holding stock and counting against the open-order limit.</summary>
    public static readonly IReadOnlyList<string> Open = [Pending, Confirmed];

    public static readonly IReadOnlyList<string> All =
        [Pending, Confirmed, Shipped, Delivered, Returned, Cancelled];

    /// <summary>
    /// Every legal transition, in one table. Anything not listed here is a 409: an order
    /// cannot be delivered before it shipped, or cancelled after it left the shop.
    /// </summary>
    public static IReadOnlyList<string> NextFrom(string status) => status switch
    {
        Pending => [Confirmed, Cancelled],
        Confirmed => [Shipped, Cancelled],
        Shipped => [Delivered],
        Delivered => [Returned],
        _ => [],
    };
}

/// <summary>How an order is paid for.</summary>
public static class PaymentMethods
{
    public const string CashOnDelivery = "cod";

    public const string Transfer = "transfer";

    public static bool IsValid(string? method) => method is CashOnDelivery or Transfer;
}

/// <summary>Where the money stands.</summary>
public static class PaymentStatuses
{
    public const string Unpaid = "unpaid";

    public const string Paid = "paid";

    public const string Refunded = "refunded";
}

/// <summary>How an order is fulfilled.</summary>
public static class Fulfilments
{
    public const string Delivery = "delivery";

    public const string Pickup = "pickup";
}

/// <summary>The rules the storefront enforces, in one place.</summary>
public static partial class StorefrontRules
{
    /// <summary>Three open orders per phone, so one person cannot hold the whole shelf.</summary>
    public const int MaxOpenOrdersPerPhone = 3;

    /// <summary>An unpaid transfer stops holding stock after a day.</summary>
    public static readonly TimeSpan TransferHold = TimeSpan.FromHours(24);

    public const int MaxItemsPerOrder = 50;

    public const int MaxNoteLength = 500;

    /// <summary>A guest's name, on a page the shop reads back.</summary>
    public const int MaxNameLength = 120;

    /// <summary>The delivery address a guest sends, as the JSON it is stored as.</summary>
    public const int MaxAddressLength = 2000;

    /// <summary>
    /// The whole body of an anonymous storefront write. A guest has no account to hold
    /// responsible for what they send, so the request itself is the limit.
    /// </summary>
    public const int MaxGuestBodyBytes = 16 * 1024;

    public const int DefaultPageSize = 50;

    public const int MaxPageSize = 200;

    /// <summary>An Egyptian mobile: 010, 011, 012 or 015 and eight digits.</summary>
    public static bool IsValidPhone(string? phone) =>
        phone is { Length: 11 }
        && System.Text.RegularExpressions.Regex.IsMatch(phone, "^01[0125][0-9]{8}$");

    public static string NormalizePhone(string? phone) =>
        new string((phone ?? string.Empty).Where(char.IsDigit).ToArray());
}
