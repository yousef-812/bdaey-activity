namespace Bdaey.Api.Inventory;

/// <summary>A branch as the API returns it.</summary>
public sealed record BranchRecord(Guid Id, string Name, bool IsActive, bool IsOnline, int SafetyReserve);

/// <summary>What a caller sends to create a branch.</summary>
public sealed record BranchInput(string? Name, bool? IsActive, bool? IsOnline, int? SafetyReserve);

/// <summary>One row of stock, with what is actually available to sell.</summary>
public sealed record StockRow(
    Guid BranchId,
    Guid VariantId,
    string Sku,
    int OnHand,
    int Reserved,
    int Available,
    DateTime UpdatedAt);

/// <summary>One page of stock.</summary>
public sealed record StockPage(List<StockRow> Items, string? NextCursor);

/// <summary>One movement of stock.</summary>
public sealed record MovementRecord(
    long Id,
    Guid BranchId,
    Guid VariantId,
    int Delta,
    string Kind,
    string? RefType,
    Guid? RefId,
    decimal? UnitCost,
    string? Note,
    Guid? ActorUserId,
    DateTime CreatedAt);

/// <summary>One page of movements.</summary>
public sealed record MovementPage(List<MovementRecord> Items, string? NextCursor);

/// <summary>A reservation as the API returns it.</summary>
public sealed record ReservationRecord(
    Guid Id,
    Guid BranchId,
    Guid VariantId,
    int Quantity,
    string Status,
    string? RefType,
    Guid? RefId,
    DateTime? ExpiresAt);

/// <summary>What a caller sends to hold stock.</summary>
public sealed record ReserveInput(
    Guid? BranchId,
    Guid? VariantId,
    int? Quantity,
    string? RefType,
    Guid? RefId,
    DateTime? ExpiresAt);

/// <summary>A receipt that has been posted.</summary>
public sealed record ReceiptRecord(
    Guid Id,
    Guid BranchId,
    string? Note,
    List<ReceiptLineRecord> Lines,
    DateTime CreatedAt,
    bool Replayed = false);

/// <summary>One posted receipt line.</summary>
public sealed record ReceiptLineRecord(Guid VariantId, int Quantity, decimal? UnitCost);

/// <summary>What a caller sends to receive goods.</summary>
public sealed record ReceiptInput(Guid? BranchId, List<ReceiptLineInput>? Lines, string? Note);

/// <summary>One line of an incoming receipt.</summary>
public sealed record ReceiptLineInput(Guid? VariantId, int? Quantity, decimal? UnitCost);

/// <summary>What a caller sends to write stock off or on by hand.</summary>
public sealed record AdjustmentInput(Guid? BranchId, Guid? VariantId, int? Delta, string? Note);

/// <summary>A transfer between branches.</summary>
public sealed record TransferRecord(
    Guid Id,
    Guid FromBranchId,
    Guid ToBranchId,
    string Status,
    List<TransferLineRecord> Lines,
    DateTime CreatedAt,
    DateTime? SentAt,
    DateTime? ReceivedAt);

/// <summary>One line of a transfer.</summary>
public sealed record TransferLineRecord(Guid VariantId, int Quantity);

/// <summary>What a caller sends to move goods.</summary>
public sealed record TransferInput(Guid? FromBranchId, Guid? ToBranchId, List<TransferLineInput>? Lines);

/// <summary>One line of a transfer being created.</summary>
public sealed record TransferLineInput(Guid? VariantId, int? Quantity);

/// <summary>A count in progress.</summary>
public sealed record CountRecord(
    Guid Id,
    Guid BranchId,
    string Status,
    List<CountLineRecord> Lines,
    DateTime CreatedAt,
    DateTime? AppliedAt);

/// <summary>One scanned line.</summary>
public sealed record CountLineRecord(Guid VariantId, int Counted, int OnHandAtScan, int Difference);

/// <summary>What a caller sends to start a count.</summary>
public sealed record CountInput(Guid? BranchId);

/// <summary>One scanned line as a caller sends it.</summary>
public sealed record CountScanInput(Guid? VariantId, int? Counted);

/// <summary>How an inventory write ended.</summary>
public enum InventoryOutcome
{
    Ok,
    NotFound,
    Conflict,
    Rejected,

    /// <summary>There is not enough stock to do it. A conflict of fact, not of input.</summary>
    Insufficient,

    /// <summary>
    /// The plan does not allow another one of these: the shop has used the branches it was
    /// granted. A conflict with the subscription, not with the request.
    /// </summary>
    Limited,
}

/// <summary>The result of an inventory write.</summary>
public sealed record InventoryResult<T>(InventoryOutcome Outcome, T? Value, string? Message)
{
    /// <summary>With <see cref="InventoryOutcome.Limited"/>: the number the plan allows, so the answer can say it.</summary>
    public int? Granted { get; init; }

    public static InventoryResult<T> Ok(T value) => new(InventoryOutcome.Ok, value, null);

    public static InventoryResult<T> NotFound(string message) => new(InventoryOutcome.NotFound, default, message);

    public static InventoryResult<T> Conflict(string message) => new(InventoryOutcome.Conflict, default, message);

    public static InventoryResult<T> Rejected(string message) => new(InventoryOutcome.Rejected, default, message);

    public static InventoryResult<T> Insufficient(string message) => new(InventoryOutcome.Insufficient, default, message);

    public static InventoryResult<T> Limited(int granted, string message) =>
        new(InventoryOutcome.Limited, default, message) { Granted = granted };
}

/// <summary>The rules the inventory enforces, in one place.</summary>
public static class InventoryRules
{
    public const int MaxBranchNameLength = 120;

    public const int MaxLinesPerDocument = 200;

    public const int MaxNoteLength = 1000;

    public const int DefaultPageSize = 50;

    public const int MaxPageSize = 200;

    /// <summary>What a branch can sell: what is on the shelf minus what is promised, minus the reserve.</summary>
    public static int Available(int onHand, int reserved, int safetyReserve) =>
        Math.Max(0, onHand - reserved - safetyReserve);

    public static string? CheckQuantity(int? quantity) =>
        quantity is null or <= 0 ? "quantity must be a positive number" : null;
}
