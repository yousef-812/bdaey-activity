using System.Security.Claims;
using System.Text.Json;
using Bdaey.Api.Identity;

namespace Bdaey.Api.Billing;

/// <summary>
/// The platform's billing and operations API: what it sells, who owes what, the money that
/// arrived, what it spent, the profit that comes out of that, the tickets tenants open, and
/// the service grants that decide what each shop may use.
///
/// Every endpoint here is mapped on the platform group, so it needs a platform session that
/// has passed the second factor. The tenant is always named by the platform in the path or
/// the body; nothing here reads a tenant from a header.
/// </summary>
public static class BillingEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static IEndpointRouteBuilder MapBillingEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/platform").RequireAuthorization(Platform.PlatformEndpoints.MfaPolicy);

        // What the platform sells. A price is data: the owner has not set one, so both are
        // nullable and a service without a price cannot be invoiced automatically.
        group.MapGet("/services", ListServicesAsync);
        group.MapPut("/services/{code}", UpsertServiceAsync);

        group.MapGet("/subscriptions", ListSubscriptionsAsync);
        group.MapPut("/subscriptions/{tenantId:guid}/{serviceCode}", SaveSubscriptionAsync);

        group.MapGet("/invoices", ListInvoicesAsync);
        group.MapPost("/invoices", CreateInvoiceAsync);
        group.MapGet("/invoices/{id:guid}", GetInvoiceAsync);
        group.MapPost("/invoices/{id:guid}/payments", ConfirmPaymentAsync);

        group.MapPost("/expenses", CreateExpenseAsync);
        group.MapGet("/reports/profit", ProfitAsync);

        group.MapGet("/tickets", ListTicketsAsync);
        group.MapPost("/tickets", CreateTicketAsync);
        group.MapGet("/tickets/{id:guid}", GetTicketAsync);
        group.MapPost("/tickets/{id:guid}/messages", AddTicketMessageAsync);
        group.MapPatch("/tickets/{id:guid}", UpdateTicketAsync);
        group.MapGet("/feedback", ListFeedbackAsync);

        // A tenant's service grants: the gate every module endpoint reads.
        group.MapGet("/tenants/{tenantId:guid}/services", ListTenantServicesAsync);
        group.MapPut("/tenants/{tenantId:guid}/services/{code}", SetTenantServiceAsync);
        group.MapGet("/tenants/{tenantId:guid}/grants", ListGrantsAsync);

        return endpoints;
    }

    private static async Task<IResult> ListServicesAsync(BillingStore store, CancellationToken ct) =>
        Results.Json(await store.ListServicesAsync(ct), Json);

    private static async Task<IResult> UpsertServiceAsync(
        string code,
        HttpContext context,
        BillingStore store,
        ServiceInput request,
        CancellationToken ct)
    {
        if (Reject(context) is { } rejected)
        {
            return rejected;
        }

        var trimmed = code.Trim();
        if (trimmed.Length == 0 || trimmed.Length > 40)
        {
            return Results.BadRequest(new { error = "code must be between 1 and 40 characters" });
        }

        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return Results.BadRequest(new { error = "name is required" });
        }

        var view = await store.UpsertServiceAsync(
            trimmed,
            request.Name.Trim(),
            request.IsActive ?? true,
            CurrentAdminId(context),
            ct);

        return Results.Json(view, Json);
    }

    private static async Task<IResult> ListSubscriptionsAsync(
        Guid? tenantId,
        BillingStore store,
        CancellationToken ct) =>
        Results.Json(await store.ListSubscriptionsAsync(tenantId, ct), Json);

    private static async Task<IResult> SaveSubscriptionAsync(
        Guid tenantId,
        string serviceCode,
        HttpContext context,
        BillingStore store,
        SubscriptionInput request,
        CancellationToken ct)
    {
        if (Reject(context) is { } rejected)
        {
            return rejected;
        }

        if (!SubscriptionCycles.All.Contains(request.Cycle, StringComparer.Ordinal))
        {
            return Results.BadRequest(new { error = $"cycle must be one of: {string.Join(", ", SubscriptionCycles.All)}" });
        }

        if (!SubscriptionStatuses.All.Contains(request.Status, StringComparer.Ordinal))
        {
            return Results.BadRequest(new { error = $"status must be one of: {string.Join(", ", SubscriptionStatuses.All)}" });
        }

        if (request.PeriodEnd <= request.PeriodStart)
        {
            return Results.BadRequest(new { error = "periodEnd must be after periodStart" });
        }

        var id = await store.SaveSubscriptionAsync(
            null,
            tenantId,
            serviceCode.Trim(),
            request.Cycle,
            request.Status,
            request.PeriodStart,
            request.PeriodEnd,
            CurrentAdminId(context),
            ct);

        return Results.Json(new { id }, Json);
    }

    private static async Task<IResult> ListInvoicesAsync(
        Guid? tenantId,
        int? limit,
        BillingStore store,
        CancellationToken ct) =>
        Results.Json(await store.ListInvoicesAsync(tenantId, limit ?? 50, ct), Json);

    private static async Task<IResult> CreateInvoiceAsync(
        HttpContext context,
        BillingStore store,
        PriceStore prices,
        InvoiceInput request,
        CancellationToken ct)
    {
        if (Reject(context) is { } rejected)
        {
            return rejected;
        }

        // A service invoice is priced from the version in force when its period starts, never
        // from the current row: an invoice that has been issued must not move when a price does.
        List<InvoiceLine>? priced = null;
        if (!string.IsNullOrWhiteSpace(request.ServiceCode))
        {
            var start = request.PeriodStart ?? DateTime.UtcNow;
            var version = await prices.InForceAsync(
                request.ServiceCode!.Trim(), DateOnly.FromDateTime(start), ct);
            if (version is null)
            {
                return Results.BadRequest(new { error = "no price is in force for that service on that date" });
            }

            // An unknown cycle used to fall through to the monthly figure, which would bill a
            // shop monthly for something nobody sells monthly.
            if (!SubscriptionCycles.All.Contains(request.Cycle, StringComparer.Ordinal))
            {
                return Results.BadRequest(new { error = $"cycle must be one of: {string.Join(", ", SubscriptionCycles.All)}" });
            }

            var amount = string.Equals(request.Cycle, SubscriptionCycles.Yearly, StringComparison.Ordinal)
                ? version.YearlyPrice
                : version.MonthlyPrice;
            if (amount is null)
            {
                return Results.BadRequest(new { error = "that price version has no figure for that cycle" });
            }

            // A priced invoice of zero is not an invoice: it would close a period for free.
            if (amount <= 0)
            {
                return Results.BadRequest(new { error = "an invoice total must be greater than zero" });
            }

            // The line names its service, so a payment of this invoice can extend exactly the
            // entitlement it bought, and carries the terms it was priced from so the amount can
            // be explained later without recomputing it.
            priced =
            [
                new InvoiceLine(
                    $"{request.ServiceCode} {request.Cycle} {version.EffectiveMonth:yyyy-MM}",
                    amount.Value,
                    request.ServiceCode,
                    System.Text.Json.JsonSerializer.Serialize(new
                    {
                        month = version.EffectiveMonth.ToString("yyyy-MM"),
                        cycle = request.Cycle,
                        priceVersionId = version.Id,
                    })),
            ];
        }

        if (priced is null && (request.Lines is null || request.Lines.Count == 0))
        {
            return Results.BadRequest(new { error = "an invoice needs at least one line, or a service and a cycle" });
        }

        if (priced is not null)
        {
            var pricedDueAt = request.DueAt ?? DateTime.UtcNow.AddDays(14);
            var pricedView = await store.CreateInvoiceAsync(
                request.SubjectTenantId, priced, pricedDueAt, CurrentAdminId(context), ct);
            return Results.Json(pricedView, Json, statusCode: StatusCodes.Status201Created);
        }

        if (request.Lines.Count > 50)
        {
            return Results.BadRequest(new { error = "an invoice takes at most 50 lines" });
        }

        var lines = new List<InvoiceLine>(request.Lines.Count);
        foreach (var line in request.Lines)
        {
            if (string.IsNullOrWhiteSpace(line.Description))
            {
                return Results.BadRequest(new { error = "every line needs a description" });
            }

            if (line.Amount < 0)
            {
                return Results.BadRequest(new { error = "a line amount cannot be negative" });
            }

            lines.Add(new InvoiceLine(line.Description.Trim(), Math.Round(line.Amount, BillingRules.MoneyScale, MidpointRounding.AwayFromZero)));
        }

        // The total is what the lines add up to, never a number the caller supplies.
        if (lines.Sum(line => line.Amount) <= 0)
        {
            return Results.BadRequest(new { error = "an invoice total must be greater than zero" });
        }

        var dueAt = request.DueAt ?? DateTime.UtcNow.AddDays(14);
        var view = await store.CreateInvoiceAsync(request.SubjectTenantId, lines, dueAt, CurrentAdminId(context), ct);
        return Results.Json(view, Json, statusCode: StatusCodes.Status201Created);
    }

    private static async Task<IResult> GetInvoiceAsync(Guid id, BillingStore store, CancellationToken ct)
    {
        var invoice = await store.GetInvoiceAsync(id, ct);
        return invoice is null ? Results.NotFound(new { error = "no such invoice" }) : Results.Json(invoice, Json);
    }

    private static async Task<IResult> ConfirmPaymentAsync(
        Guid id,
        HttpContext context,
        BillingStore store,
        PaymentInput request,
        CancellationToken ct)
    {
        if (Reject(context) is { } rejected)
        {
            return rejected;
        }

        if (!PaymentMethods.IsValid(request.Method))
        {
            return Results.BadRequest(new { error = $"method must be one of: {string.Join(", ", PaymentMethods.All)}" });
        }

        var reference = request.Reference?.Trim() ?? string.Empty;
        if (reference.Length == 0)
        {
            return Results.BadRequest(new { error = "a payment needs the reference it was made with" });
        }

        if (request.Amount <= 0)
        {
            return Results.BadRequest(new { error = "an amount must be greater than zero" });
        }

        var outcome = await store.ConfirmPaymentAsync(
            id,
            request.Method,
            reference,
            Math.Round(request.Amount, BillingRules.MoneyScale, MidpointRounding.AwayFromZero),
            CurrentAdminId(context) ?? Guid.Empty,
            ct);

        return outcome.Result switch
        {
            PaymentResult.Ok => Results.Json(outcome, Json),
            PaymentResult.NotFound => Results.NotFound(new { error = "no such invoice" }),
            PaymentResult.AlreadyPaid => Results.Conflict(new { error = "already_paid" }),
            _ => Results.Conflict(new { error = "duplicate_reference" }),
        };
    }

    private static async Task<IResult> CreateExpenseAsync(
        HttpContext context,
        BillingStore store,
        ExpenseInput request,
        CancellationToken ct)
    {
        if (Reject(context) is { } rejected)
        {
            return rejected;
        }

        if (string.IsNullOrWhiteSpace(request.Category) || string.IsNullOrWhiteSpace(request.Description))
        {
            return Results.BadRequest(new { error = "category and description are required" });
        }

        if (request.Amount <= 0)
        {
            return Results.BadRequest(new { error = "an amount must be greater than zero" });
        }

        var id = await store.CreateExpenseAsync(
            request.Category.Trim(),
            request.Description.Trim(),
            Math.Round(request.Amount, BillingRules.MoneyScale, MidpointRounding.AwayFromZero),
            request.IncurredOn,
            CurrentAdminId(context),
            ct);

        return Results.Json(new { id }, Json, statusCode: StatusCodes.Status201Created);
    }

    private static async Task<IResult> ProfitAsync(
        DateOnly? from,
        DateOnly? to,
        BillingStore store,
        CancellationToken ct)
    {
        var end = to ?? DateOnly.FromDateTime(DateTime.UtcNow);
        var start = from ?? new DateOnly(end.Year, end.Month, 1);
        if (end < start)
        {
            return Results.BadRequest(new { error = "to must be on or after from" });
        }

        return Results.Json(await store.ProfitAsync(start, end, ct), Json);
    }

    private static async Task<IResult> ListTicketsAsync(Guid? tenantId, BillingStore store, CancellationToken ct) =>
        Results.Json(await store.ListTicketsAsync(tenantId, ct), Json);

    private static async Task<IResult> CreateTicketAsync(
        HttpContext context,
        BillingStore store,
        TicketInput request,
        CancellationToken ct)
    {
        if (Reject(context) is { } rejected)
        {
            return rejected;
        }

        if (string.IsNullOrWhiteSpace(request.Subject) || string.IsNullOrWhiteSpace(request.Body))
        {
            return Results.BadRequest(new { error = "subject and body are required" });
        }

        var id = await store.CreateTicketAsync(
            request.SubjectTenantId,
            request.Subject.Trim(),
            request.Body.Trim(),
            TicketAuthors.Platform,
            CurrentAdminId(context),
            ct);

        return Results.Json(new { id }, Json, statusCode: StatusCodes.Status201Created);
    }

    private static async Task<IResult> GetTicketAsync(Guid id, BillingStore store, CancellationToken ct)
    {
        var messages = await store.ListTicketMessagesAsync(id, null, ct);
        var ticket = (await store.ListTicketsAsync(null, ct)).FirstOrDefault(candidate => candidate.Id == id);
        if (ticket is null)
        {
            return Results.NotFound(new { error = "no such ticket" });
        }

        return Results.Json(new { ticket, messages }, Json);
    }

    private static async Task<IResult> AddTicketMessageAsync(
        Guid id,
        HttpContext context,
        BillingStore store,
        TicketMessageInput request,
        CancellationToken ct)
    {
        if (Reject(context) is { } rejected)
        {
            return rejected;
        }

        if (string.IsNullOrWhiteSpace(request.Body))
        {
            return Results.BadRequest(new { error = "body is required" });
        }

        var added = await store.AddTicketMessageAsync(
            id, Guid.Empty, request.Body.Trim(), TicketAuthors.Platform, CurrentAdminId(context), ct);

        return added ? Results.NoContent() : Results.NotFound(new { error = "no such ticket" });
    }

    private static async Task<IResult> UpdateTicketAsync(
        Guid id,
        HttpContext context,
        BillingStore store,
        TicketStatusInput request,
        CancellationToken ct)
    {
        if (Reject(context) is { } rejected)
        {
            return rejected;
        }

        if (!TicketStatuses.All.Contains(request.Status, StringComparer.Ordinal))
        {
            return Results.BadRequest(new { error = $"status must be one of: {string.Join(", ", TicketStatuses.All)}" });
        }

        var closed = await store.CloseTicketAsync(id, request.Status, CurrentAdminId(context), ct);
        return closed ? Results.NoContent() : Results.NotFound(new { error = "no such ticket" });
    }

    private static async Task<IResult> ListFeedbackAsync(Guid? tenantId, BillingStore store, CancellationToken ct) =>
        Results.Json(await store.ListFeedbackAsync(tenantId, ct), Json);

    /// <summary>
    /// What this shop has of every service: the platform's record, the gate's row, and the dates
    /// the invoice armed. Read only; the write is the route above, which is the only one that
    /// touches either table.
    /// </summary>
    private static async Task<IResult> ListGrantsAsync(
        Guid tenantId,
        BillingStore store,
        CancellationToken ct) =>
        Results.Json(await store.ListGrantsAsync(tenantId, ct), Json);

    private static async Task<IResult> ListTenantServicesAsync(
        Guid tenantId,
        BillingStore store,
        CancellationToken ct) =>
        Results.Json(await store.ListTenantServicesAsync(tenantId, ct), Json);

    private static async Task<IResult> SetTenantServiceAsync(
        Guid tenantId,
        string code,
        HttpContext context,
        BillingStore store,
        TenantServiceInput request,
        CancellationToken ct)
    {
        if (Reject(context) is { } rejected)
        {
            return rejected;
        }

        var quota = string.IsNullOrWhiteSpace(request.Quota) ? "{}" : request.Quota;

        try
        {
            // Parsed here so a malformed quota is a 400 and not a database error.
            using var _ = JsonDocument.Parse(quota);
        }
        catch (JsonException)
        {
            return Results.BadRequest(new { error = "quota must be a JSON object" });
        }

        // A quantity is how many of the thing the shop may have: the offline branches, today.
        // Left out, the row keeps the number it has, so re-granting a service never silently
        // takes branches away from a shop that paid for them.
        if (request.Quantity is { } quantity && (quantity < 0 || quantity > 1000))
        {
            return Results.BadRequest(new { error = "quantity must be between 0 and 1000" });
        }

        await store.SetTenantServiceAsync(
            tenantId, code.Trim(), request.Enabled, quota, request.Quantity, CurrentAdminId(context), ct);

        return Results.Json(
            new { tenantId, code = code.Trim(), enabled = request.Enabled, quantity = request.Quantity }, Json);
    }

    /// <summary>
    /// The check every write shares: a JSON body and an Origin this host accepts. The CSRF
    /// token is checked by the middleware; these two are the endpoint's own share of it.
    /// </summary>
    private static IResult? Reject(HttpContext context)
    {
        if (!IsJsonContentType(context.Request.ContentType))
        {
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        }

        if (!RequestOrigin.Matches(context.Request))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        return null;
    }

    private static bool IsJsonContentType(string? contentType) =>
        contentType is not null &&
        contentType.Split(';')[0].Trim().Equals("application/json", StringComparison.OrdinalIgnoreCase);

    private static decimal? Money(decimal? amount) =>
        amount is null ? null : Math.Round(amount.Value, BillingRules.MoneyScale, MidpointRounding.AwayFromZero);

    private static Guid? CurrentAdminId(HttpContext context) =>
        Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    private sealed record ServiceInput(string Name, bool? IsActive);

    private sealed record SubscriptionInput(string Cycle, string Status, DateTime PeriodStart, DateTime PeriodEnd);

    private sealed record InvoiceInput(Guid SubjectTenantId, List<InvoiceLine>? Lines, DateTime? DueAt, string? ServiceCode, string? Cycle, DateTime? PeriodStart);

    private sealed record PaymentInput(string Method, string Reference, decimal Amount);

    private sealed record ExpenseInput(string Category, string Description, decimal Amount, DateOnly IncurredOn);

    private sealed record TicketInput(Guid SubjectTenantId, string Subject, string Body);

    private sealed record TicketMessageInput(string Body);

    private sealed record TicketStatusInput(string Status);

    private sealed record TenantServiceInput(bool Enabled, string? Quota, int? Quantity);
}
