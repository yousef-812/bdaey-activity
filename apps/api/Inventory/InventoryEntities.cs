namespace Bdaey.Api.Inventory;

/// <summary>
/// A branch: a place with stock. Exactly one branch per tenant is the online one, which is
/// the branch a web order takes from; the rest are shops and stores.
/// </summary>
public class Branch
{
    public Guid TenantId { get; set; }

    public Guid Id { get; set; }

    public required string Name { get; set; }

    public bool IsActive { get; set; }

    public bool IsOnline { get; set; }

    /// <summary>Stock that is never sold online, so a shop always has something on the shelf.</summary>
    public int SafetyReserve { get; set; }

    public DateTime CreatedAt { get; set; }
}

/// <summary>
/// How much of a variant a branch has, and how much of that is already promised.
///
/// on_hand carries no check: a later offline sale may take it negative, and the count that
/// follows is how a shop finds out. reserved is what cannot be sold twice, so it can never
/// be negative - a reservation is released or consumed, never un-counted.
/// </summary>
public class Stock
{
    public Guid TenantId { get; set; }

    public Guid BranchId { get; set; }

    public Guid VariantId { get; set; }

    public int OnHand { get; set; }

    public int Reserved { get; set; }

    public DateTime UpdatedAt { get; set; }
}

/// <summary>
/// Every change to stock, written in the same transaction as the balance it explains. It is
/// append only: the app role has SELECT and INSERT, and no way to change or remove a row.
/// </summary>
public class StockMovement
{
    public Guid TenantId { get; set; }

    public long Id { get; set; }

    public Guid BranchId { get; set; }

    public Guid VariantId { get; set; }

    /// <summary>The change itself, never zero.</summary>
    public int Delta { get; set; }

    /// <summary>receive, sale, return, transfer_out, transfer_in, count or adjust.</summary>
    public required string Kind { get; set; }

    /// <summary>What caused it: receipt, transfer, count, adjustment, reservation.</summary>
    public string? RefType { get; set; }

    public Guid? RefId { get; set; }

    public decimal? UnitCost { get; set; }

    public string? Note { get; set; }

    public Guid? ActorUserId { get; set; }

    public DateTime CreatedAt { get; set; }
}

/// <summary>
/// Stock promised to something that has not been paid for yet: a web checkout holding the
/// last unit while the card is authorised.
/// </summary>
public class Reservation
{
    public Guid TenantId { get; set; }

    public Guid Id { get; set; }

    public Guid BranchId { get; set; }

    public Guid VariantId { get; set; }

    public int Quantity { get; set; }

    public string? RefType { get; set; }

    public Guid? RefId { get; set; }

    /// <summary>held, consumed or released.</summary>
    public required string Status { get; set; }

    public DateTime? ExpiresAt { get; set; }

    public DateTime CreatedAt { get; set; }
}

/// <summary>Goods that arrived at a branch.</summary>
public class Receipt
{
    public Guid TenantId { get; set; }

    public Guid Id { get; set; }

    public Guid BranchId { get; set; }

    public string? Note { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTime CreatedAt { get; set; }

    /// <summary>
    /// The caller's Idempotency-Key when it sent one. Unique per shop, so a retried POST lands on
    /// the receipt it already created instead of posting the goods a second time.
    /// </summary>
    public string? IdempotencyKey { get; set; }

    /// <summary>
    /// A hash of the request that created the receipt. The same key with the same body is a
    /// replay; the same key with a different body is refused, because returning the first
    /// receipt for a different payload could hide a second delivery.
    /// </summary>
    public string? IdempotencyHash { get; set; }
}

/// <summary>One line of a receipt: how much of a variant, and what it cost.</summary>
public class ReceiptLine
{
    public Guid TenantId { get; set; }

    public Guid Id { get; set; }

    public Guid ReceiptId { get; set; }

    public Guid VariantId { get; set; }

    public int Quantity { get; set; }

    public decimal? UnitCost { get; set; }
}

/// <summary>
/// Goods moving between two branches. Stock leaves the source when it is sent and arrives at
/// the destination when it is received, so a transfer in flight is visible as neither.
/// </summary>
public class Transfer
{
    public Guid TenantId { get; set; }

    public Guid Id { get; set; }

    public Guid FromBranchId { get; set; }

    public Guid ToBranchId { get; set; }

    /// <summary>draft, sent, received or cancelled.</summary>
    public required string Status { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime? SentAt { get; set; }

    public DateTime? ReceivedAt { get; set; }
}

/// <summary>One line of a transfer.</summary>
public class TransferLine
{
    public Guid TenantId { get; set; }

    public Guid Id { get; set; }

    public Guid TransferId { get; set; }

    public Guid VariantId { get; set; }

    public int Quantity { get; set; }
}

/// <summary>A physical count in progress at one branch.</summary>
public class StockCount
{
    public Guid TenantId { get; set; }

    public Guid Id { get; set; }

    public Guid BranchId { get; set; }

    /// <summary>open, applied or cancelled.</summary>
    public required string Status { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime? AppliedAt { get; set; }
}

/// <summary>
/// One scanned line: what was counted, and what the system believed at the moment of the
/// scan. The difference between the two is the adjustment, so a sale that happens between
/// the scan and the apply is not silently reverted.
/// </summary>
public class StockCountLine
{
    public Guid TenantId { get; set; }

    public Guid Id { get; set; }

    public Guid CountId { get; set; }

    public Guid VariantId { get; set; }

    public int Counted { get; set; }

    public int OnHandAtScan { get; set; }

    public DateTime CreatedAt { get; set; }
}
