using Npgsql;

namespace Bdaey.Api.Billing;

/// <summary>
/// A shop's own account: the services it has, its invoices, its usage and its tickets.
///
/// The tables behind this are the platform's, and the application role has no grant on any of
/// them, so this reads and writes them on the platform connection the API process already
/// holds. What keeps one shop out of another's account is not a grant but the filter: the
/// tenant is always the one the host resolved for this request, taken from the session, never
/// from a query string or a body. A caller cannot name a tenant here at all.
/// </summary>
public sealed class AccountStore
{
    private readonly Tenancy.ITenantContext _tenant;
    private readonly IConfiguration _configuration;

    public AccountStore(Tenancy.ITenantContext tenant, IConfiguration configuration)
    {
        _tenant = tenant;
        _configuration = configuration;
    }

    private Guid TenantId => _tenant.TenantId;

    public Task<List<AccountServiceView>> ListServicesAsync(CancellationToken cancellationToken) =>
        RunAsync(
            async (connection, transaction, tenantId, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    select s.code, s.name, coalesce(ts.enabled, false)
                    from services s
                    left join tenant_services ts on ts.service_code = s.code and ts.tenant_id = @tenant
                    where s.is_active
                    order by s.code
                    """;
                command.Parameters.AddWithValue("@tenant", tenantId);

                var rows = new List<AccountServiceView>();
                await using var reader = await command.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    rows.Add(new AccountServiceView(reader.GetString(0), reader.GetString(1), reader.GetBoolean(2), "{}"));
                }

                return rows;
            },
            cancellationToken);

    public Task<List<InvoiceView>> ListInvoicesAsync(int limit, CancellationToken cancellationToken) =>
        RunAsync(
            async (connection, transaction, tenantId, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    select id, number, subject_tenant_id, total, due_at, status, issued_at, reminded_at, paid_at
                    from invoices
                    where subject_tenant_id = @tenant
                    order by issued_at desc
                    limit @limit
                    """;
                command.Parameters.AddWithValue("@tenant", tenantId);
                command.Parameters.AddWithValue("@limit", Math.Clamp(limit, 1, 200));

                var rows = new List<InvoiceView>();
                await using var reader = await command.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    rows.Add(new InvoiceView(
                        reader.GetGuid(0), reader.GetString(1), reader.GetGuid(2), reader.GetDecimal(3),
                        reader.GetDateTime(4), reader.GetString(5), reader.GetDateTime(6),
                        reader.IsDBNull(7) ? null : reader.GetDateTime(7),
                        reader.IsDBNull(8) ? null : reader.GetDateTime(8)));
                }

                return rows;
            },
            cancellationToken);

    public Task<List<AccountUsageView>> ListUsageAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        RunAsync(
            async (connection, transaction, tenantId, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    select day, metric, quantity
                    from usage_records
                    where tenant_id = @tenant and day >= @from and day <= @to
                    order by day desc, metric
                    limit 200
                    """;
                command.Parameters.AddWithValue("@tenant", tenantId);
                command.Parameters.AddWithValue("@from", from);
                command.Parameters.AddWithValue("@to", to);

                var rows = new List<AccountUsageView>();
                await using var reader = await command.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    rows.Add(new AccountUsageView(reader.GetFieldValue<DateOnly>(0), reader.GetString(1), reader.GetInt64(2)));
                }

                return rows;
            },
            cancellationToken);

    public Task<List<TicketView>> ListTicketsAsync(CancellationToken cancellationToken) =>
        RunAsync(
            async (connection, transaction, tenantId, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    select id, subject_tenant_id, subject, status, opened_by, created_at, updated_at
                    from tickets
                    where subject_tenant_id = @tenant
                    order by updated_at desc
                    limit 200
                    """;
                command.Parameters.AddWithValue("@tenant", tenantId);

                var rows = new List<TicketView>();
                await using var reader = await command.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    rows.Add(new TicketView(
                        reader.GetGuid(0), reader.GetGuid(1), reader.GetString(2), reader.GetString(3),
                        reader.IsDBNull(4) ? null : reader.GetGuid(4),
                        reader.GetDateTime(5), reader.GetDateTime(6)));
                }

                return rows;
            },
            cancellationToken);

    public Task<List<NotificationView>> ListNotificationsAsync(CancellationToken cancellationToken) =>
        RunAsync(
            async (connection, transaction, tenantId, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    select id, subject_tenant_id, kind, channel, service_code, effective_month, body, created_at, read_at
                    from notifications
                    where subject_tenant_id = @tenant
                    order by created_at desc
                    limit 200
                    """;
                command.Parameters.AddWithValue("@tenant", tenantId);

                var rows = new List<NotificationView>();
                await using var reader = await command.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    rows.Add(new NotificationView(
                        reader.GetGuid(0), reader.GetGuid(1), reader.GetString(2), reader.GetString(3),
                        reader.IsDBNull(4) ? null : reader.GetString(4),
                        reader.IsDBNull(5) ? null : reader.GetFieldValue<DateOnly>(5),
                        reader.GetString(6), reader.GetDateTime(7),
                        reader.IsDBNull(8) ? null : reader.GetDateTime(8)));
                }

                return rows;
            },
            cancellationToken);

    /// <summary>Marks one of this shop's own notices as read. Another shop's id changes nothing.</summary>
    public Task<bool> MarkNotificationReadAsync(Guid notificationId, CancellationToken cancellationToken) =>
        RunAsync(
            async (connection, transaction, tenantId, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    update notifications set read_at = now()
                    where id = @id and subject_tenant_id = @tenant and read_at is null
                    """;
                command.Parameters.AddWithValue("@id", notificationId);
                command.Parameters.AddWithValue("@tenant", tenantId);
                return await command.ExecuteNonQueryAsync(ct) == 1;
            },
            cancellationToken);

    /// <summary>
    /// One ticket and its messages, or null when the id is not this shop's. The tenant is part
    /// of the lookup, so another shop's id answers exactly like an id that does not exist.
    /// </summary>
    public Task<(TicketView Ticket, List<TicketMessageView> Messages)?> GetTicketAsync(
        Guid ticketId,
        CancellationToken cancellationToken) =>
        RunAsync<(TicketView Ticket, List<TicketMessageView> Messages)?>(
            async (connection, transaction, tenantId, ct) =>
            {
                TicketView? ticket = null;
                await using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText = """
                        select id, subject_tenant_id, subject, status, opened_by, created_at, updated_at
                        from tickets
                        where id = @id and subject_tenant_id = @tenant
                        """;
                    command.Parameters.AddWithValue("@id", ticketId);
                    command.Parameters.AddWithValue("@tenant", tenantId);

                    await using var reader = await command.ExecuteReaderAsync(ct);
                    if (await reader.ReadAsync(ct))
                    {
                        ticket = new TicketView(
                            reader.GetGuid(0), reader.GetGuid(1), reader.GetString(2), reader.GetString(3),
                            reader.IsDBNull(4) ? null : reader.GetGuid(4),
                            reader.GetDateTime(5), reader.GetDateTime(6));
                    }
                }

                if (ticket is null)
                {
                    return null;
                }

                var messages = new List<TicketMessageView>();
                await using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText = """
                        select id, author_kind, author_id, body, created_at
                        from ticket_messages
                        where ticket_id = @id
                        order by created_at
                        limit 200
                        """;
                    command.Parameters.AddWithValue("@id", ticketId);

                    await using var reader = await command.ExecuteReaderAsync(ct);
                    while (await reader.ReadAsync(ct))
                    {
                        messages.Add(new TicketMessageView(
                            reader.GetGuid(0), reader.GetString(1),
                            reader.IsDBNull(2) ? null : reader.GetGuid(2),
                            reader.GetString(3), reader.GetDateTime(4)));
                    }
                }

                return (ticket, messages);
            },
            cancellationToken);

    public Task<Guid> CreateTicketAsync(
        string subject,
        string body,
        Guid openedBy,
        CancellationToken cancellationToken) =>
        RunAsync(
            async (connection, transaction, tenantId, ct) =>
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
                    ticket.Parameters.AddWithValue("@openedBy", openedBy);
                    ticketId = (Guid)(await ticket.ExecuteScalarAsync(ct))!;
                }

                await using (var message = connection.CreateCommand())
                {
                    message.Transaction = transaction;
                    message.CommandText = """
                        insert into ticket_messages (ticket_id, author_kind, author_id, body)
                        values (@ticket, 'tenant', @author, @body)
                        """;
                    message.Parameters.AddWithValue("@ticket", ticketId);
                    message.Parameters.AddWithValue("@author", openedBy);
                    message.Parameters.AddWithValue("@body", body);
                    await message.ExecuteNonQueryAsync(ct);
                }

                return ticketId;
            },
            cancellationToken);

    public Task<bool> AddMessageAsync(
        Guid ticketId,
        string body,
        Guid authorId,
        CancellationToken cancellationToken) =>
        RunAsync(
            async (connection, transaction, tenantId, ct) =>
            {
                // The update names the tenant too: a message cannot be added to another shop's
                // conversation by guessing its id.
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    with mine as (
                        select id from tickets where id = @ticket and subject_tenant_id = @tenant
                    ), inserted as (
                        insert into ticket_messages (ticket_id, author_kind, author_id, body)
                        select id, 'tenant', @author, @body from mine
                        returning ticket_id
                    )
                    update tickets set status = 'open', updated_at = now()
                    where id in (select ticket_id from inserted)
                    returning id
                    """;
                command.Parameters.AddWithValue("@ticket", ticketId);
                command.Parameters.AddWithValue("@tenant", tenantId);
                command.Parameters.AddWithValue("@author", authorId);
                command.Parameters.AddWithValue("@body", body);

                await using var reader = await command.ExecuteReaderAsync(ct);
                return await reader.ReadAsync(ct);
            },
            cancellationToken);

    /// <summary>
    /// One short transaction on the platform connection, with the tenant set transaction-local
    /// so the tenant tables' policies agree with the filters the queries already carry.
    /// </summary>
    private async Task<T> RunAsync<T>(
        Func<NpgsqlConnection, NpgsqlTransaction, Guid, CancellationToken, Task<T>> work,
        CancellationToken cancellationToken)
    {
        var connectionString = _configuration.GetConnectionString("Platform");
        if (string.IsNullOrEmpty(connectionString))
        {
            throw new InvalidOperationException("Connection string 'Platform' is not configured.");
        }

        var tenantId = TenantId;

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = (NpgsqlTransaction)await connection.BeginTransactionAsync(cancellationToken);

        await using (var scope = connection.CreateCommand())
        {
            scope.Transaction = transaction;
            scope.CommandText = "select set_config('app.tenant_id', @tenantId, true)";
            scope.Parameters.AddWithValue("@tenantId", tenantId.ToString());
            await scope.ExecuteNonQueryAsync(cancellationToken);
        }

        var result = await work(connection, transaction, tenantId, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }
}
