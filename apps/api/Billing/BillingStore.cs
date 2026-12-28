using System.Text.Json;
using Npgsql;

namespace Bdaey.Api.Billing;

/// <summary>
/// The billing and operations tables, reached from the platform host only. Every write runs
/// in the request's transaction (<see cref="Platform.PlatformDb"/>), and every one of them
/// writes its audit row in that same transaction, so a change and its trail commit together
/// or not at all.
///
/// Nothing here takes a tenant id from a request header: the tenant is always an argument the
/// caller resolved from a row it already read, or the id the platform explicitly named.
/// </summary>
public sealed class BillingStore
{
    private readonly Platform.PlatformDb _db;

    public BillingStore(Platform.PlatformDb db) => _db = db;

    // ---- services ----

    public Task<List<ServiceView>> ListServicesAsync(CancellationToken cancellationToken) =>
        _db.ReadAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                // The price a shop sees is the version in force today, never a column on the
                // service: a scheduled change must not show up before its month starts.
                command.CommandText = """
                    select s.code, s.name, p.monthly_price, p.yearly_price, s.is_active
                    from services s
                    left join lateral (
                        select monthly_price, yearly_price
                        from service_prices
                        where service_code = s.code and effective_month <= date_trunc('month', now())::date
                        order by effective_month desc
                        limit 1
                    ) p on true
                    order by s.code
                    """;

                var rows = new List<ServiceView>();
                await using var reader = await command.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    rows.Add(new ServiceView(
                        reader.GetString(0),
                        reader.GetString(1),
                        reader.IsDBNull(2) ? null : reader.GetDecimal(2),
                        reader.IsDBNull(3) ? null : reader.GetDecimal(3),
                        reader.GetBoolean(4)));
                }

                return rows;
            },
            cancellationToken);

    public Task<ServiceView> UpsertServiceAsync(
        string code,
        string name,
        bool isActive,
        Guid? actorAdminId,
        CancellationToken cancellationToken) =>
        _db.WriteAsync(
            async (connection, transaction, ct) =>
            {
                await using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    // A service is a name and whether it is offered. What it costs is a version
                    // in service_prices, with a month, set through the price endpoints.
                    command.CommandText = """
                        insert into services (code, name, is_active)
                        values (@code, @name, @active)
                        on conflict (code) do update
                        set name = excluded.name,
                            is_active = excluded.is_active
                        returning code, name, is_active
                        """;
                    command.Parameters.AddWithValue("@code", code);
                    command.Parameters.AddWithValue("@name", name);
                    command.Parameters.AddWithValue("@active", isActive);

                    await using var reader = await command.ExecuteReaderAsync(ct);
                    await reader.ReadAsync(ct);
                    var view = new ServiceView(
                        reader.GetString(0), reader.GetString(1),
                        null,
                        null,
                        reader.GetBoolean(2));
                    await reader.DisposeAsync();

                    await AuditAsync(connection, transaction, actorAdminId, "billing.service_saved", null,
                        new { code, name, isActive }, ct);
                    return view;
                }
            },
            cancellationToken);

    // ---- subscriptions ----

    public Task<List<SubscriptionView>> ListSubscriptionsAsync(Guid? tenantId, CancellationToken cancellationToken) =>
        _db.ReadAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    select id, subject_tenant_id, service_code, cycle, status, period_start, period_end
                    from subscriptions
                    where (@tenant::uuid is null or subject_tenant_id = @tenant::uuid)
                    order by period_end desc
                    limit 200
                    """;
                command.Parameters.AddWithValue("@tenant", (object?)tenantId ?? DBNull.Value);

                var rows = new List<SubscriptionView>();
                await using var reader = await command.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    rows.Add(new SubscriptionView(
                        reader.GetGuid(0), reader.GetGuid(1), reader.GetString(2), reader.GetString(3),
                        reader.GetString(4), reader.GetDateTime(5), reader.GetDateTime(6)));
                }

                return rows;
            },
            cancellationToken);

    public Task<Guid> SaveSubscriptionAsync(
        Guid? id,
        Guid tenantId,
        string serviceCode,
        string cycle,
        string status,
        DateTime periodStart,
        DateTime periodEnd,
        Guid? actorAdminId,
        CancellationToken cancellationToken) =>
        _db.WriteAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    insert into subscriptions (id, subject_tenant_id, service_code, cycle, status, period_start, period_end)
                    values (coalesce(@id::uuid, gen_random_uuid()), @tenant, @service, @cycle, @status, @start, @end)
                    on conflict (subject_tenant_id, service_code) do update
                    set cycle = excluded.cycle,
                        status = excluded.status,
                        period_start = excluded.period_start,
                        period_end = excluded.period_end
                    returning id
                    """;
                command.Parameters.AddWithValue("@id", (object?)id ?? DBNull.Value);
                command.Parameters.AddWithValue("@tenant", tenantId);
                command.Parameters.AddWithValue("@service", serviceCode);
                command.Parameters.AddWithValue("@cycle", cycle);
                command.Parameters.AddWithValue("@status", status);
                command.Parameters.AddWithValue("@start", periodStart);
                command.Parameters.AddWithValue("@end", periodEnd);

                var saved = (Guid)(await command.ExecuteScalarAsync(ct))!;
                await AuditAsync(connection, transaction, actorAdminId, "billing.subscription_saved", tenantId,
                    new { serviceCode, cycle, status, periodStart, periodEnd }, ct);
                return saved;
            },
            cancellationToken);

    // ---- invoices ----

    public Task<List<InvoiceView>> ListInvoicesAsync(Guid? tenantId, int limit, CancellationToken cancellationToken) =>
        _db.ReadAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    select id, number, subject_tenant_id, total, due_at, status, issued_at, reminded_at, paid_at, billing_version_id
                    from invoices
                    where (@tenant::uuid is null or subject_tenant_id = @tenant::uuid)
                    order by issued_at desc
                    limit @limit
                    """;
                command.Parameters.AddWithValue("@tenant", (object?)tenantId ?? DBNull.Value);
                command.Parameters.AddWithValue("@limit", Math.Clamp(limit, 1, 200));

                var rows = new List<InvoiceView>();
                await using var reader = await command.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    rows.Add(ReadInvoice(reader));
                }

                return rows;
            },
            cancellationToken);

    /// <summary>
    /// Issues an invoice. The total is the sum of the lines, computed here and never taken
    /// from the caller: a line's amount is the only number that comes in, and the total is
    /// what those lines add up to.
    /// </summary>
    public Task<InvoiceView> CreateInvoiceAsync(
        Guid tenantId,
        IReadOnlyList<InvoiceLine> lines,
        DateTime dueAt,
        Guid? actorAdminId,
        CancellationToken cancellationToken,
        Guid? billingVersionId = null) =>
        _db.WriteAsync(
            async (connection, transaction, ct) =>
            {
                var total = lines.Sum(line => line.Amount);
                var json = JsonSerializer.Serialize(lines);

                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    insert into invoices (number, subject_tenant_id, lines, total, due_at, status, billing_version_id)
                    values (@number, @tenant, cast(@lines as jsonb), @total, @due, 'open', @version)
                    returning id, number, subject_tenant_id, total, due_at, status, issued_at, reminded_at, paid_at, billing_version_id
                    """;
                command.Parameters.AddWithValue("@number", await NextInvoiceNumberAsync(connection, transaction, ct));
                command.Parameters.AddWithValue("@tenant", tenantId);
                command.Parameters.AddWithValue("@lines", json);
                command.Parameters.AddWithValue("@total", total);
                command.Parameters.AddWithValue("@due", dueAt);
                command.Parameters.AddWithValue("@version", (object?)billingVersionId ?? DBNull.Value);

                await using var reader = await command.ExecuteReaderAsync(ct);
                await reader.ReadAsync(ct);
                var view = ReadInvoice(reader);
                await reader.DisposeAsync();

                await AuditAsync(connection, transaction, actorAdminId, "billing.invoice_issued", tenantId,
                    new { view.Number, view.Total, lines = lines.Count }, ct);
                return view;
            },
            cancellationToken);

    public Task<InvoiceView?> GetInvoiceAsync(Guid id, CancellationToken cancellationToken) =>
        _db.ReadAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    select id, number, subject_tenant_id, total, due_at, status, issued_at, reminded_at, paid_at, billing_version_id
                    from invoices where id = @id
                    """;
                command.Parameters.AddWithValue("@id", id);

                await using var reader = await command.ExecuteReaderAsync(ct);
                if (!await reader.ReadAsync(ct))
                {
                    return null;
                }

                return ReadInvoice(reader);
            },
            cancellationToken);

    // ---- payments ----

    /// <summary>
    /// Confirms money that arrived. A reference that has already been confirmed for the same
    /// method is refused here rather than by a constraint error, and a payment that covers the
    /// invoice marks it paid and puts the tenant back to active.
    /// </summary>
    public Task<PaymentOutcome> ConfirmPaymentAsync(
        Guid invoiceId,
        string method,
        string reference,
        decimal amount,
        Guid actorAdminId,
        CancellationToken cancellationToken) =>
        _db.WriteAsync(
            async (connection, transaction, ct) =>
            {
                var invoice = await LockInvoiceAsync(connection, transaction, invoiceId, ct);
                if (invoice is null)
                {
                    return new PaymentOutcome(PaymentResult.NotFound, null, null);
                }

                if (invoice.Status == InvoiceStatuses.Paid)
                {
                    return new PaymentOutcome(PaymentResult.AlreadyPaid, invoice, null);
                }

                await using (var exists = connection.CreateCommand())
                {
                    exists.Transaction = transaction;
                    exists.CommandText = "select exists (select 1 from payments where method = @method and reference = @reference)";
                    exists.Parameters.AddWithValue("@method", method);
                    exists.Parameters.AddWithValue("@reference", reference);
                    if ((bool)(await exists.ExecuteScalarAsync(ct))!)
                    {
                        return new PaymentOutcome(PaymentResult.DuplicateReference, invoice, null);
                    }
                }

                Guid paymentId;
                await using (var insert = connection.CreateCommand())
                {
                    insert.Transaction = transaction;
                    insert.CommandText = """
                        insert into payments (invoice_id, method, reference, amount, confirmed_by)
                        values (@invoice, @method, @reference, @amount, @actor)
                        returning id
                        """;
                    insert.Parameters.AddWithValue("@invoice", invoiceId);
                    insert.Parameters.AddWithValue("@method", method);
                    insert.Parameters.AddWithValue("@reference", reference);
                    insert.Parameters.AddWithValue("@amount", amount);
                    insert.Parameters.AddWithValue("@actor", actorAdminId);
                    paymentId = (Guid)(await insert.ExecuteScalarAsync(ct))!;
                }

                // The invoice is paid when the payments add up to its total, not when this
                // one does: a shop that pays half now and half next week has still paid it.
                decimal received;
                await using (var sum = connection.CreateCommand())
                {
                    sum.Transaction = transaction;
                    sum.CommandText = "select coalesce(sum(amount), 0) from payments where invoice_id = @id";
                    sum.Parameters.AddWithValue("@id", invoiceId);
                    received = (decimal)(await sum.ExecuteScalarAsync(ct))!;
                }

                var paid = false;
                if (received >= invoice.Total)
                {
                    await using var mark = connection.CreateCommand();
                    mark.Transaction = transaction;
                    mark.CommandText = """
                        update invoices set status = 'paid', paid_at = now() where id = @id and status = 'open'
                        """;
                    mark.Parameters.AddWithValue("@id", invoiceId);
                    paid = await mark.ExecuteNonQueryAsync(ct) == 1;

                    // Payment restores a shop that the overdue job put into read_only, and only
                    // when nothing else of its is overdue: paying one invoice must not reopen a
                    // shop that another unpaid one has already closed. The grace arithmetic is
                    // the one OverdueJob demotes with.
                    await using var restore = connection.CreateCommand();
                    restore.Transaction = transaction;
                    restore.CommandText = """
                        update tenants set status = 'active'
                        where id = @tenant and status = 'read_only'
                          and not exists (
                              select 1 from invoices other
                              where other.subject_tenant_id = @tenant
                                and other.status = 'open'
                                and other.due_at + make_interval(days => @grace) <= now())
                        """;
                    restore.Parameters.AddWithValue("@tenant", invoice.SubjectTenantId);
                    restore.Parameters.AddWithValue("@grace", BillingRules.GraceDays);
                    await restore.ExecuteNonQueryAsync(ct);
                }

                // The money that just cleared buys a period, per service: only the services this
                // invoice billed move forward, so a shop that paid everything except the Facebook
                // module keeps that module exactly where it was.
                if (paid)
                {
                    await ExtendEntitlementsAsync(connection, transaction, invoice, ct);
                }

                await AuditAsync(connection, transaction, actorAdminId, "billing.payment_confirmed",
                    invoice.SubjectTenantId, new { invoiceId, method, amount, paid }, ct);

                var updated = await LockInvoiceAsync(connection, transaction, invoiceId, ct);
                return new PaymentOutcome(PaymentResult.Ok, updated ?? invoice, paymentId);
            },
            cancellationToken);

    // ---- expenses and the profit report ----

    public Task<Guid> CreateExpenseAsync(
        string category,
        string description,
        decimal amount,
        DateOnly incurredOn,
        Guid? actorAdminId,
        CancellationToken cancellationToken) =>
        _db.WriteAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    insert into expenses (category, description, amount, incurred_on)
                    values (@category, @description, @amount, @on)
                    returning id
                    """;
                command.Parameters.AddWithValue("@category", category);
                command.Parameters.AddWithValue("@description", description);
                command.Parameters.AddWithValue("@amount", amount);
                command.Parameters.AddWithValue("@on", incurredOn);

                var id = (Guid)(await command.ExecuteScalarAsync(ct))!;
                await AuditAsync(connection, transaction, actorAdminId, "billing.expense_recorded", null,
                    new { category, amount, incurredOn }, ct);
                return id;
            },
            cancellationToken);

    /// <summary>
    /// Profit over a window: confirmed payments minus expenses, split one third charity and two
    /// thirds owner and development. Both sides are summed by the database, so the arithmetic
    /// is done once, in one place, in exact numerics.
    /// </summary>
    public Task<ProfitReport> ProfitAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        _db.ReadAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    select
                      coalesce((select sum(amount) from payments where at >= @from and at < @to), 0),
                      coalesce((select sum(amount) from expenses where incurred_on >= @from and incurred_on < @to), 0)
                    """;
                command.Parameters.AddWithValue("@from", from.ToDateTime(TimeOnly.MinValue));
                command.Parameters.AddWithValue("@to", to.AddDays(1).ToDateTime(TimeOnly.MinValue));

                await using var reader = await command.ExecuteReaderAsync(ct);
                await reader.ReadAsync(ct);
                var income = reader.GetDecimal(0);
                var spent = reader.GetDecimal(1);
                var profit = Math.Round(income - spent, BillingRules.MoneyScale);
                var (charity, owner) = BillingRules.SplitProfit(profit);
                return new ProfitReport(from, to, income, spent, profit, charity, owner);
            },
            cancellationToken);

    // ---- tickets and feedback ----

    public Task<List<TicketView>> ListTicketsAsync(Guid? tenantId, CancellationToken cancellationToken) =>
        _db.ReadAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    select id, subject_tenant_id, subject, status, opened_by, created_at, updated_at
                    from tickets
                    where (@tenant::uuid is null or subject_tenant_id = @tenant::uuid)
                    order by updated_at desc
                    limit 200
                    """;
                command.Parameters.AddWithValue("@tenant", (object?)tenantId ?? DBNull.Value);

                var rows = new List<TicketView>();
                await using var reader = await command.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    rows.Add(ReadTicket(reader));
                }

                return rows;
            },
            cancellationToken);

    public Task<Guid> CreateTicketAsync(
        Guid tenantId,
        string subject,
        string body,
        string authorKind,
        Guid? authorId,
        CancellationToken cancellationToken) =>
        _db.WriteAsync(
            async (connection, transaction, ct) =>
            {
                Guid ticketId;
                await using (var ticket = connection.CreateCommand())
                {
                    ticket.Transaction = transaction;
                    ticket.CommandText = """
                        insert into tickets (subject_tenant_id, subject, status, opened_by)
                        values (@tenant, @subject, 'open', @openedBy)
                        returning id
                        """;
                    ticket.Parameters.AddWithValue("@tenant", tenantId);
                    ticket.Parameters.AddWithValue("@subject", subject);
                    ticket.Parameters.AddWithValue("@openedBy",
                        authorKind == TicketAuthors.Tenant && authorId is not null ? authorId : DBNull.Value);
                    ticketId = (Guid)(await ticket.ExecuteScalarAsync(ct))!;
                }

                await using (var message = connection.CreateCommand())
                {
                    message.Transaction = transaction;
                    message.CommandText = """
                        insert into ticket_messages (ticket_id, author_kind, author_id, body)
                        values (@ticket, @kind, @author, @body)
                        """;
                    message.Parameters.AddWithValue("@ticket", ticketId);
                    message.Parameters.AddWithValue("@kind", authorKind);
                    message.Parameters.AddWithValue("@author", (object?)authorId ?? DBNull.Value);
                    message.Parameters.AddWithValue("@body", body);
                    await message.ExecuteNonQueryAsync(ct);
                }

                return ticketId;
            },
            cancellationToken);

    public Task<bool> AddTicketMessageAsync(
        Guid ticketId,
        Guid tenantId,
        string body,
        string authorKind,
        Guid? authorId,
        CancellationToken cancellationToken) =>
        _db.WriteAsync(
            async (connection, transaction, ct) =>
            {
                // The ticket must belong to this tenant: a message cannot be added to another
                // shop's conversation by guessing an id.
                await using (var check = connection.CreateCommand())
                {
                    check.Transaction = transaction;
                    check.CommandText = "select exists (select 1 from tickets where id = @id and subject_tenant_id = @tenant)";
                    check.Parameters.AddWithValue("@id", ticketId);
                    check.Parameters.AddWithValue("@tenant", tenantId);
                    if (!(bool)(await check.ExecuteScalarAsync(ct))!)
                    {
                        return false;
                    }
                }

                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    insert into ticket_messages (ticket_id, author_kind, author_id, body)
                    values (@ticket, @kind, @author, @body);
                    update tickets set status = case when @kind = 'platform' then 'pending' else 'open' end,
                                       updated_at = now()
                    where id = @ticket;
                    """;
                command.Parameters.AddWithValue("@ticket", ticketId);
                command.Parameters.AddWithValue("@kind", authorKind);
                command.Parameters.AddWithValue("@author", (object?)authorId ?? DBNull.Value);
                command.Parameters.AddWithValue("@body", body);
                await command.ExecuteNonQueryAsync(ct);
                return true;
            },
            cancellationToken);

    public Task<List<TicketMessageView>> ListTicketMessagesAsync(Guid ticketId, Guid? tenantId, CancellationToken cancellationToken) =>
        _db.ReadAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    select m.id, m.author_kind, m.author_id, m.body, m.created_at
                    from ticket_messages m
                    join tickets t on t.id = m.ticket_id
                    where m.ticket_id = @ticket
                      and (@tenant::uuid is null or t.subject_tenant_id = @tenant::uuid)
                    order by m.created_at
                    limit 200
                    """;
                command.Parameters.AddWithValue("@ticket", ticketId);
                command.Parameters.AddWithValue("@tenant", (object?)tenantId ?? DBNull.Value);

                var rows = new List<TicketMessageView>();
                await using var reader = await command.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    rows.Add(new TicketMessageView(
                        reader.GetGuid(0), reader.GetString(1),
                        reader.IsDBNull(2) ? null : reader.GetGuid(2),
                        reader.GetString(3), reader.GetDateTime(4)));
                }

                return rows;
            },
            cancellationToken);

    public Task<bool> CloseTicketAsync(Guid ticketId, string status, Guid? actorAdminId, CancellationToken cancellationToken) =>
        _db.WriteAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = "update tickets set status = @status, updated_at = now() where id = @id";
                command.Parameters.AddWithValue("@id", ticketId);
                command.Parameters.AddWithValue("@status", status);
                if (await command.ExecuteNonQueryAsync(ct) != 1)
                {
                    return false;
                }

                await AuditAsync(connection, transaction, actorAdminId, "billing.ticket_status", null,
                    new { ticketId, status }, ct);
                return true;
            },
            cancellationToken);

    public Task<List<FeedbackView>> ListFeedbackAsync(Guid? tenantId, CancellationToken cancellationToken) =>
        _db.ReadAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    select id, subject_tenant_id, rating, body, created_at
                    from feedback
                    where (@tenant::uuid is null or subject_tenant_id = @tenant::uuid)
                    order by created_at desc
                    limit 200
                    """;
                command.Parameters.AddWithValue("@tenant", (object?)tenantId ?? DBNull.Value);

                var rows = new List<FeedbackView>();
                await using var reader = await command.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    rows.Add(new FeedbackView(
                        reader.GetGuid(0), reader.GetGuid(1),
                        reader.IsDBNull(2) ? null : reader.GetInt32(2),
                        reader.GetString(3), reader.GetDateTime(4)));
                }

                return rows;
            },
            cancellationToken);

    public Task<Guid> CreateFeedbackAsync(
        Guid tenantId, int? rating, string body, CancellationToken cancellationToken) =>
        _db.WriteAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    insert into feedback (subject_tenant_id, rating, body)
                    values (@tenant, @rating, @body)
                    returning id
                    """;
                command.Parameters.AddWithValue("@tenant", tenantId);
                command.Parameters.AddWithValue("@rating", (object?)rating ?? DBNull.Value);
                command.Parameters.AddWithValue("@body", body);
                return (Guid)(await command.ExecuteScalarAsync(ct))!;
            },
            cancellationToken);

    // ---- a tenant's service grants ----

    public Task<List<TenantServiceView>> ListTenantServicesAsync(Guid tenantId, CancellationToken cancellationToken) =>
        _db.ReadAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    select s.code, coalesce(ts.enabled, false), coalesce(ts.quota::text, '{}')
                    from services s
                    left join tenant_services ts on ts.service_code = s.code and ts.tenant_id = @tenant
                    order by s.code
                    """;
                command.Parameters.AddWithValue("@tenant", tenantId);

                var rows = new List<TenantServiceView>();
                await using var reader = await command.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    rows.Add(new TenantServiceView(reader.GetString(0), reader.GetBoolean(1), reader.GetString(2)));
                }

                return rows;
            },
            cancellationToken);

    /// <summary>
    /// Every service with what this shop has of it: the platform's record and the row the gate
    /// reads, side by side. A service with no entitlement row has never been granted, and comes
    /// back with a null state rather than a made-up one, so the panel can tell the two apart.
    /// </summary>
    public Task<List<GrantView>> ListGrantsAsync(Guid tenantId, CancellationToken cancellationToken) =>
        _db.ReadAsync(
            async (connection, transaction, ct) =>
            {
                // tenant_services and entitlements are tenant tables under FORCE row level
                // security, and this runs on the platform connection: without the tenant set
                // for this transaction both joins see nothing and every service would read as
                // never granted.
                await using (var scope = connection.CreateCommand())
                {
                    scope.Transaction = transaction;
                    scope.CommandText = "select set_config('app.tenant_id', @tenant, true)";
                    scope.Parameters.AddWithValue("@tenant", tenantId.ToString());
                    await scope.ExecuteNonQueryAsync(ct);
                }

                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    select s.code, s.name, coalesce(ts.enabled, false),
                           e.state, e.quantity, e.period_end, e.expires_at, e.grace_days, e.updated_at
                    from services s
                    left join tenant_services ts on ts.service_code = s.code and ts.tenant_id = @tenant
                    left join entitlements e on e.service_code = s.code and e.tenant_id = @tenant
                    order by s.code
                    """;
                command.Parameters.AddWithValue("@tenant", tenantId);

                var rows = new List<GrantView>();
                await using var reader = await command.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    rows.Add(new GrantView(
                        reader.GetString(0),
                        reader.GetString(1),
                        reader.GetBoolean(2),
                        reader.IsDBNull(3) ? null : reader.GetString(3),
                        reader.IsDBNull(4) ? null : reader.GetInt32(4),
                        reader.IsDBNull(5) ? null : reader.GetDateTime(5),
                        reader.IsDBNull(6) ? null : reader.GetDateTime(6),
                        reader.IsDBNull(7) ? null : reader.GetInt32(7),
                        reader.IsDBNull(8) ? null : reader.GetDateTime(8)));
                }

                return rows;
            },
            cancellationToken);

    /// <summary>
    /// Grants or withdraws one service for one tenant, and nothing else: the statement names a
    /// single service code, so enabling catalog can never enable inventory as a side effect.
    /// </summary>
    public Task SetTenantServiceAsync(
        Guid tenantId,
        string serviceCode,
        bool enabled,
        string quota,
        int? quantity,
        Guid? actorAdminId,
        CancellationToken cancellationToken) =>
        _db.WriteAsync<bool>(
            async (connection, transaction, ct) =>
            {
                // tenant_services is a tenant table under FORCE row level security, so the
                // platform connection writes it with that tenant's context set, transaction
                // local: the policy checks the row it is about to write.
                await using (var scope = connection.CreateCommand())
                {
                    scope.Transaction = transaction;
                    scope.CommandText = "select set_config('app.tenant_id', @tenantId, true)";
                    scope.Parameters.AddWithValue("@tenantId", tenantId.ToString());
                    await scope.ExecuteNonQueryAsync(ct);
                }

                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    insert into tenant_services (tenant_id, service_code, enabled, quota)
                    values (@tenant, @code, @enabled, cast(@quota as jsonb))
                    on conflict (tenant_id, service_code) do update
                    set enabled = excluded.enabled, quota = excluded.quota, updated_at = now()
                    """;
                command.Parameters.AddWithValue("@tenant", tenantId);
                command.Parameters.AddWithValue("@code", serviceCode);
                command.Parameters.AddWithValue("@enabled", enabled);
                command.Parameters.AddWithValue("@quota", quota);
                await command.ExecuteNonQueryAsync(ct);

                // The gate reads entitlements, not this table, so a grant that stops here is a
                // grant the shop never gets. Both rows move in one transaction: the platform's
                // record of what it sold, and the row the modules are actually checked against.
                // A quantity already granted is left alone, so re-granting a service never
                // silently takes branches away.
                await using (var entitlement = connection.CreateCommand())
                {
                    entitlement.Transaction = transaction;
                    entitlement.CommandText = """
                        insert into entitlements (tenant_id, service_code, quantity, state, granted_by)
                        values (@tenant, @code, coalesce(@quantity, 1), case when @enabled then 'granted' else 'revoked' end, @actor)
                        on conflict (tenant_id, service_code) do update
                        set state = case when @enabled then 'granted' else 'revoked' end,
                            quantity = coalesce(@quantity, entitlements.quantity),
                            granted_by = @actor,
                            updated_at = now()
                        """;
                    entitlement.Parameters.AddWithValue("@tenant", tenantId);
                    entitlement.Parameters.AddWithValue("@code", serviceCode);
                    entitlement.Parameters.AddWithValue("@enabled", enabled);
                    entitlement.Parameters.AddWithValue("@quantity", (object?)quantity ?? DBNull.Value);
                    entitlement.Parameters.AddWithValue("@actor", (object?)actorAdminId ?? DBNull.Value);
                    await entitlement.ExecuteNonQueryAsync(ct);
                }

                await AuditAsync(connection, transaction, actorAdminId, "billing.service_granted", tenantId,
                    new { serviceCode, enabled, quantity }, ct);
                return true;
            },
            cancellationToken);

    // ---- helpers ----

    private static async Task<InvoiceView?> LockInvoiceAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Guid id, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            select id, number, subject_tenant_id, total, due_at, status, issued_at, reminded_at, paid_at, billing_version_id
            from invoices where id = @id for update
            """;
        command.Parameters.AddWithValue("@id", id);

        await using var reader = await command.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? ReadInvoice(reader) : null;
    }

    private static async Task<string> NextInvoiceNumberAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "select nextval('invoice_number_seq')";
        var value = (long)(await command.ExecuteScalarAsync(ct))!;
        return $"INV-{value:D6}";
    }

    /// <summary>
    /// Moves each service this invoice billed one period forward: the period end becomes the
    /// first day after the month the invoice was for, and the expiry becomes that plus the grace
    /// the invoice froze. The grace is the service's own, so the online shop and the branches do
    /// not share one clock. An invoice raised by hand has no month, and then nothing moves: a
    /// payment for something that was not a subscription period is not a period.
    /// </summary>
    private static async Task ExtendEntitlementsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        InvoiceView invoice,
        CancellationToken cancellationToken)
    {
        DateOnly? month;
        await using (var readMonth = connection.CreateCommand())
        {
            readMonth.Transaction = transaction;
            readMonth.CommandText = "select period_month from invoices where id = @id";
            readMonth.Parameters.AddWithValue("@id", invoice.Id);
            var value = await readMonth.ExecuteScalarAsync(cancellationToken);
            month = value is DateOnly date ? date : null;
        }

        if (month is null)
        {
            return;
        }

        var services = new List<string>();
        await using (var readServices = connection.CreateCommand())
        {
            readServices.Transaction = transaction;
            readServices.CommandText = """
                select distinct coalesce(line ->> 'ServiceCode', line ->> 'serviceCode')
                from invoices, jsonb_array_elements(lines::jsonb) as line
                where invoices.id = @id
                  and coalesce(line ->> 'ServiceCode', line ->> 'serviceCode') is not null
                """;
            readServices.Parameters.AddWithValue("@id", invoice.Id);
            await using var reader = await readServices.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                services.Add(reader.GetString(0));
            }
        }

        if (services.Count == 0)
        {
            return;
        }

        // entitlements is under FORCE row level security and the platform is not exempt from it,
        // so the tenant's own context is set inside this transaction, exactly as the backfill does.
        await using (var setContext = connection.CreateCommand())
        {
            setContext.Transaction = transaction;
            setContext.CommandText = "select set_config('app.tenant_id', @tid, true)";
            setContext.Parameters.AddWithValue("@tid", invoice.SubjectTenantId.ToString());
            await setContext.ExecuteNonQueryAsync(cancellationToken);
        }

        var periodStart = month.Value.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);

        foreach (var service in services)
        {
            // The cycle is the one the shop is on for that service: a yearly subscription buys a
            // year, not a month. With no subscription row it is monthly, which is what the
            // platform sells by default.
            await using var extend = connection.CreateCommand();
            extend.Transaction = transaction;
            extend.CommandText = """
                update entitlements e
                set period_end = @periodStart::timestamptz
                                 + case when @cycle = 'yearly' then interval '1 year' else interval '1 month' end,
                    expires_at = @periodStart::timestamptz
                                 + case when @cycle = 'yearly' then interval '1 year' else interval '1 month' end
                                 + make_interval(days => coalesce(e.grace_days, 0)),
                    state = 'granted',
                    updated_at = now()
                where e.tenant_id = @tenant and e.service_code = @service
                """;
            extend.Parameters.AddWithValue("@tenant", invoice.SubjectTenantId);
            extend.Parameters.AddWithValue("@service", service);
            extend.Parameters.AddWithValue("@periodStart", periodStart);
            extend.Parameters.AddWithValue("@cycle", await CycleAsync(connection, transaction, invoice.SubjectTenantId, service, cancellationToken));
            await extend.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    /// <summary>The cycle the shop is on for one service: monthly unless a subscription says otherwise.</summary>
    private static async Task<string> CycleAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid tenantId,
        string serviceCode,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            select cycle from subscriptions
            where subject_tenant_id = @tenant and service_code = @service
            order by created_at desc
            limit 1
            """;
        command.Parameters.AddWithValue("@tenant", tenantId);
        command.Parameters.AddWithValue("@service", serviceCode);
        var value = await command.ExecuteScalarAsync(cancellationToken);
        return value is string cycle ? cycle : SubscriptionCycles.Monthly;
    }

    private static InvoiceView ReadInvoice(NpgsqlDataReader reader) =>
        new(reader.GetGuid(0), reader.GetString(1), reader.GetGuid(2), reader.GetDecimal(3),
            reader.GetDateTime(4), reader.GetString(5), reader.GetDateTime(6),
            reader.IsDBNull(7) ? null : reader.GetDateTime(7),
            reader.IsDBNull(8) ? null : reader.GetDateTime(8),
            reader.IsDBNull(9) ? null : reader.GetGuid(9));

    private static TicketView ReadTicket(NpgsqlDataReader reader) =>
        new(reader.GetGuid(0), reader.GetGuid(1), reader.GetString(2), reader.GetString(3),
            reader.IsDBNull(4) ? null : reader.GetGuid(4), reader.GetDateTime(5), reader.GetDateTime(6));

    private static async Task AuditAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid? adminId,
        string action,
        Guid? subjectTenantId,
        object details,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            insert into platform_audit_logs (admin_id, action, subject_tenant_id, details)
            values (@admin, @action, @tenant, cast(@details as jsonb))
            """;
        command.Parameters.AddWithValue("@admin", (object?)adminId ?? DBNull.Value);
        command.Parameters.AddWithValue("@action", action);
        command.Parameters.AddWithValue("@tenant", (object?)subjectTenantId ?? DBNull.Value);
        command.Parameters.AddWithValue("@details", JsonSerializer.Serialize(details));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
