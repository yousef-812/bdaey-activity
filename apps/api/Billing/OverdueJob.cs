using Npgsql;

namespace Bdaey.Api.Billing;

/// <summary>What one run of the overdue job did.</summary>
public sealed record OverdueOutcome(int Reminded, IReadOnlyList<Guid> ReadOnlyTenants);

/// <summary>
/// The overdue job: one reminder per overdue invoice, then, once the grace period has run out,
/// the shop goes read_only until it pays.
///
/// Both steps are conditional updates, so running the job twice - or two runs overlapping -
/// does the same thing once: a reminder is written only where there is none yet, and a shop is
/// put into read_only only while it is still active. Payment puts it back to active in
/// <see cref="BillingStore.ConfirmPaymentAsync"/>; nothing here ever takes a shop out of
/// read_only on its own.
///
/// The clock is a <see cref="TimeProvider"/>, not the database's now(), so a test can stand
/// exactly on the grace boundary and check which side of it the shop is on.
///
/// It runs on the schema owner's connection, like the order expiry job: it is not a request,
/// nobody's host resolves a tenant for it, and the tables it writes belong to the platform.
/// </summary>
public sealed class OverdueJob
{
    private readonly IConfiguration _configuration;
    private readonly TimeProvider _clock;

    public OverdueJob(IConfiguration configuration, TimeProvider clock)
    {
        _configuration = configuration;
        _clock = clock;
    }

    public async Task<OverdueOutcome> RunAsync(CancellationToken cancellationToken)
    {
        var connectionString = _configuration.GetConnectionString("Migrations");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "The overdue job needs the schema owner's connection string; ConnectionStrings:Migrations is not set.");
        }

        var now = _clock.GetUtcNow().UtcDateTime;

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        // The reminder: an invoice that is past its due date and has never been reminded. The
        // row it writes is the record that a reminder went out.
        var reminded = 0;
        await using (var remind = connection.CreateCommand())
        {
            remind.Transaction = transaction;
            remind.CommandText = """
                update invoices set reminded_at = @now
                where status = 'open' and due_at < @now and reminded_at is null
                """;
            remind.Parameters.AddWithValue("@now", now);
            reminded = await remind.ExecuteNonQueryAsync(cancellationToken);
        }

        // The consequence: seven days after the due date, and still open, the shop reads only.
        // due_at + 7 days <= now, so the boundary itself is already overdue.
        var readOnly = new List<Guid>();
        await using (var demote = connection.CreateCommand())
        {
            demote.Transaction = transaction;
            demote.CommandText = """
                update tenants set status = 'read_only'
                where status = 'active'
                  and id in (
                      select subject_tenant_id from invoices
                      where status = 'open' and due_at + make_interval(days => @grace) <= @now
                  )
                returning id
                """;
            demote.Parameters.AddWithValue("@grace", BillingRules.GraceDays);
            demote.Parameters.AddWithValue("@now", now);

            await using var reader = await demote.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                readOnly.Add(reader.GetGuid(0));
            }
        }

        await transaction.CommitAsync(cancellationToken);
        return new OverdueOutcome(reminded, readOnly);
    }
}
