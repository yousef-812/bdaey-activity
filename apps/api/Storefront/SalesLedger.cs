using Npgsql;

namespace Bdaey.Api.Storefront;

/// <summary>
/// What the online shop sold, one row per fact, append only. A refund is a second row, never
/// an edit of the first: that is what lets a month be recomputed later and come out the same.
/// The application role may select and insert; nothing may change or remove a row.
/// </summary>
public class SalesLedgerEntry
{
    public Guid TenantId { get; set; }

    public long Id { get; set; }

    public Guid OrderId { get; set; }

    /// <summary>sale, return or void.</summary>
    public required string Kind { get; set; }

    /// <summary>Goods only: the order's subtotal after its discount, never the delivery fee.</summary>
    public decimal Amount { get; set; }

    public DateTime OccurredAt { get; set; }
}

/// <summary>The three facts the ledger records.</summary>
public static class SalesLedgerKinds
{
    /// <summary>An order was delivered: the shop earned the goods amount.</summary>
    public const string Sale = "sale";

    /// <summary>A delivered order came back: the goods amount is taken off the month it returns in.</summary>
    public const string Return = "return";

    /// <summary>A sale was reversed for a reason other than a return. No transition produces one today.</summary>
    public const string Void = "void";

    public static readonly string[] All = [Sale, Return, Void];

    public static bool IsValid(string? kind) => kind is not null && All.Contains(kind, StringComparer.Ordinal);
}

/// <summary>
/// Writes the ledger inside the caller's transaction, so an order and the money fact it
/// produced land together or not at all. Amounts are always positive; the kind says which way
/// the money went, which keeps the sum readable in SQL.
/// </summary>
public static class SalesLedger
{
    public static async Task AppendAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid tenantId,
        Guid orderId,
        string kind,
        decimal amount,
        CancellationToken cancellationToken)
    {
        if (!SalesLedgerKinds.IsValid(kind))
        {
            throw new ArgumentException("the ledger does not record that kind of fact", nameof(kind));
        }

        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            insert into sales_ledger (tenant_id, order_id, kind, amount)
            values (@tenant, @order, @kind, @amount)
            """;
        command.Parameters.AddWithValue("@tenant", tenantId);
        command.Parameters.AddWithValue("@order", orderId);
        command.Parameters.AddWithValue("@kind", kind);
        command.Parameters.AddWithValue("@amount", amount);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
