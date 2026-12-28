namespace Bdaey.Api.Billing;

/// <summary>
/// What the platform sells, one row per service. The price is data, not code: the owner has
/// not fixed prices yet, so both are nullable and a service with no price cannot be
/// invoiced automatically. The code is the identity the tenant side gates on.
/// </summary>
public class Service
{
    /// <summary>A short stable code, such as catalog or inventory. Primary key.</summary>
    public required string Code { get; set; }

    public required string Name { get; set; }


    public bool IsActive { get; set; }

    public DateTime CreatedAt { get; set; }
}

/// <summary>
/// One tenant's subscription to one service. There is at most one per pair, so a shop
/// cannot end up with two prices for the same thing.
/// </summary>
public class Subscription
{
    public Guid Id { get; set; }

    public Guid SubjectTenantId { get; set; }

    public required string ServiceCode { get; set; }

    /// <summary>monthly or yearly.</summary>
    public required string Cycle { get; set; }

    /// <summary>active, past_due or cancelled.</summary>
    public required string Status { get; set; }

    public DateTime PeriodStart { get; set; }

    public DateTime PeriodEnd { get; set; }

    public DateTime CreatedAt { get; set; }
}

/// <summary>
/// What a tenant owes. The lines are the invoice's own copy of what was sold, in jsonb, so
/// a later price change never rewrites an invoice that has already been issued.
/// </summary>
public class Invoice
{
    public Guid Id { get; set; }

    /// <summary>The number a person quotes when they pay. Unique across the platform.</summary>
    public required string Number { get; set; }

    public Guid SubjectTenantId { get; set; }

    /// <summary>[{"description": "...", "amount": 100.00}], and a setup fee is one of these lines.</summary>
    public required string Lines { get; set; }

    public decimal Total { get; set; }

    public DateTime DueAt { get; set; }

    /// <summary>open, paid or void.</summary>
    public required string Status { get; set; }

    public DateTime IssuedAt { get; set; }

    /// <summary>When the one reminder for this invoice went out. Null until it has.</summary>
    public DateTime? RemindedAt { get; set; }

    public DateTime? PaidAt { get; set; }

    /// <summary>
    /// The commercial terms this invoice was priced from, so a later question about an old
    /// amount is answered by the row that produced it and not by today's numbers.
    /// </summary>
    public Guid? BillingVersionId { get; set; }

    /// <summary>
    /// The month this invoice bills, as its first day. It is what makes a month invoiced once:
    /// the unique index over tenant and month refuses a second invoice, so a re-run of the
    /// monthly job leaves an issued invoice untouched. Null for an invoice raised by hand.
    /// </summary>
    public DateOnly? PeriodMonth { get; set; }
}

/// <summary>
/// Money that arrived. A reference is the bank's or the wallet's own identifier and is
/// unique per method, so the same transfer cannot be confirmed twice by two administrators.
/// </summary>
public class Payment
{
    public Guid Id { get; set; }

    public Guid InvoiceId { get; set; }

    /// <summary>cash, bank_transfer or wallet.</summary>
    public required string Method { get; set; }

    public required string Reference { get; set; }

    public decimal Amount { get; set; }

    /// <summary>The platform administrator who confirmed it.</summary>
    public Guid? ConfirmedBy { get; set; }

    public DateTime At { get; set; }
}

/// <summary>What the platform spends. Profit is confirmed payments minus these.</summary>
public class Expense
{
    public Guid Id { get; set; }

    public required string Category { get; set; }

    public required string Description { get; set; }

    public decimal Amount { get; set; }

    public DateOnly IncurredOn { get; set; }

    public DateTime CreatedAt { get; set; }
}

/// <summary>A support ticket a tenant opened and the platform answers.</summary>
public class Ticket
{
    public Guid Id { get; set; }

    public Guid SubjectTenantId { get; set; }

    public required string Subject { get; set; }

    /// <summary>open, pending or closed.</summary>
    public required string Status { get; set; }

    /// <summary>The tenant user who opened it. Null when the platform opened it.</summary>
    public Guid? OpenedBy { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }
}

/// <summary>One message on a ticket, from either side.</summary>
public class TicketMessage
{
    public Guid Id { get; set; }

    public Guid TicketId { get; set; }

    /// <summary>tenant or platform: which side wrote it.</summary>
    public required string AuthorKind { get; set; }

    /// <summary>The tenant user or the platform administrator, depending on AuthorKind.</summary>
    public Guid? AuthorId { get; set; }

    public required string Body { get; set; }

    public DateTime CreatedAt { get; set; }
}

/// <summary>What a tenant thought of the product. Read by the platform, never edited.</summary>
public class Feedback
{
    public Guid Id { get; set; }

    public Guid SubjectTenantId { get; set; }

    /// <summary>One to five, or null when the tenant left no rating.</summary>
    public int? Rating { get; set; }

    public required string Body { get; set; }

    public DateTime CreatedAt { get; set; }
}

/// <summary>
/// Which services a tenant may use. Tenant table, under row level security: the
/// application role may read it and nothing else, so only the platform can change it.
/// </summary>
public class TenantService
{
    public Guid TenantId { get; set; }

    public required string ServiceCode { get; set; }

    public bool Enabled { get; set; }

    /// <summary>What the plan allows, as jsonb. Empty when the plan sets no quota.</summary>
    public required string Quota { get; set; }

    public DateTime UpdatedAt { get; set; }
}

/// <summary>
/// What a tenant actually used, one row per day and metric. The application role writes
/// these; nothing else reads them but the tenant's own account page and the platform.
/// </summary>
public class UsageRecord
{
    public Guid TenantId { get; set; }

    public DateOnly Day { get; set; }

    public required string Metric { get; set; }

    public long Quantity { get; set; }
}
