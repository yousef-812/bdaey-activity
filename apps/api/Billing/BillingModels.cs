namespace Bdaey.Api.Billing;

/// <summary>One row of the service catalogue, as the platform sees it.</summary>
public sealed record ServiceView(string Code, string Name, decimal? MonthlyPrice, decimal? YearlyPrice, bool IsActive);

/// <summary>One subscription, as the platform sees it.</summary>
public sealed record SubscriptionView(
    Guid Id, Guid SubjectTenantId, string ServiceCode, string Cycle, string Status,
    DateTime PeriodStart, DateTime PeriodEnd);

/// <summary>
/// One line of an invoice. The amount is the only number the caller supplies. The service code
/// says which entitlement a payment of this line extends, and the detail is the sum behind the
/// amount when the line was computed rather than set (a commission month, for instance), so an
/// issued invoice can always be explained without recomputing it.
/// </summary>
public sealed record InvoiceLine(string Description, decimal Amount, string? ServiceCode = null, string? Detail = null);

/// <summary>One invoice, as the platform and the tenant see it.</summary>
public sealed record InvoiceView(
    Guid Id, string Number, Guid SubjectTenantId, decimal Total, DateTime DueAt, string Status,
    DateTime IssuedAt, DateTime? RemindedAt, DateTime? PaidAt, Guid? BillingVersionId = null);

public enum PaymentResult
{
    Ok,
    NotFound,
    AlreadyPaid,
    DuplicateReference,
}

/// <summary>What confirming a payment did, and to which invoice.</summary>
public sealed record PaymentOutcome(PaymentResult Result, InvoiceView? Invoice, Guid? PaymentId);

/// <summary>The profit over a window, with the split the owner asked for.</summary>
public sealed record ProfitReport(
    DateOnly From, DateOnly To, decimal Income, decimal Expenses, decimal Profit,
    decimal Charity, decimal OwnerAndDevelopment);

public sealed record TicketView(
    Guid Id, Guid SubjectTenantId, string Subject, string Status, Guid? OpenedBy,
    DateTime CreatedAt, DateTime UpdatedAt);

public sealed record TicketMessageView(
    Guid Id, string AuthorKind, Guid? AuthorId, string Body, DateTime CreatedAt);

public sealed record FeedbackView(
    Guid Id, Guid SubjectTenantId, int? Rating, string Body, DateTime CreatedAt);

/// <summary>One service and whether this tenant may use it.</summary>
public sealed record TenantServiceView(string Code, bool Enabled, string Quota);

/// <summary>
/// One service as the platform's grants panel shows it: what the platform recorded selling, and
/// the row the gate actually reads. Null state and quantity mean the shop was never granted it,
/// which is a different thing from revoked and has to look different on the screen.
/// </summary>
public sealed record GrantView(
    string Code,
    string Name,
    bool Enabled,
    string? State,
    int? Quantity,
    DateTime? PeriodEnd,
    DateTime? ExpiresAt,
    int? GraceDays,
    DateTime? UpdatedAt);

/// <summary>What a tenant is shown about its own account.</summary>
public sealed record AccountServiceView(string Code, string Name, bool Enabled, string Quota);

public sealed record AccountUsageView(DateOnly Day, string Metric, long Quantity);
