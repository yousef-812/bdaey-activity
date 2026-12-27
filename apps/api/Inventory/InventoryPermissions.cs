namespace Bdaey.Api.Inventory;

/// <summary>
/// The inventory's permissions.
///
/// - inventory.read: every role. A cashier has to see what is on the shelf.
/// - inventory.manage: the owner only. Branches, receipts, transfers and counts.
/// - inventory.adjust: the owner only, and separate from manage on purpose: writing stock
///   off is the one thing that changes what the books say without a document behind it.
/// </summary>
public static class InventoryPermissions
{
    public const string Read = "inventory:read";

    public const string Manage = "inventory:manage";

    public const string Adjust = "inventory:adjust";
}

/// <summary>The kinds of movement a stock change can be.</summary>
public static class MovementKinds
{
    public const string Receive = "receive";

    public const string Sale = "sale";

    public const string Return = "return";

    public const string TransferOut = "transfer_out";

    public const string TransferIn = "transfer_in";

    public const string Count = "count";

    public const string Adjust = "adjust";
}

/// <summary>The states a reservation can be in.</summary>
public static class ReservationStatus
{
    public const string Held = "held";

    public const string Consumed = "consumed";

    public const string Released = "released";
}

/// <summary>The states a transfer can be in.</summary>
public static class TransferStatus
{
    public const string Draft = "draft";

    public const string Sent = "sent";

    public const string Received = "received";

    public const string Cancelled = "cancelled";
}

/// <summary>The states a count can be in.</summary>
public static class CountStatus
{
    public const string Open = "open";

    public const string Applied = "applied";

    public const string Cancelled = "cancelled";
}
