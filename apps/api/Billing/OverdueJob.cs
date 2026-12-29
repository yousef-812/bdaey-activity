using Npgsql;

namespace Bdaey.Api.Billing;

/// <summary>What one run of the overdue job did.</summary>
public sealed record OverdueOutcome(int Reminded);

/// <summary>
/// The overdue job: one reminder per invoice that is past its due date.
///
/// It is deliberately not the thing that stops a shop. A shop stops module by module, on the
/// date each service's own grace runs out: the grace is armed when the period is billed
/// (<see cref="MonthlyInvoiceJob"/>), and the service gate refuses an expired service by
/// itself (<see cref="ServiceGateMiddleware"/>), so nothing has to sweep the tenants to make
/// that happen. Ten days of online grace and twenty of offline are a property of the terms,
/// not of a job.
///
/// An earlier version of this job also flipped the whole tenant to read_only seven days after
/// the due date. That is gone: it stopped a whole shop on a date the owner never set. read_only
/// is still a real status - the platform panel sets it by hand to suspend a shop - and nothing
/// automatic sets it or clears it any more.
///
/// The reminder is a conditional update, so running the job twice - or two runs overlapping -
/// writes one reminder and not two: a reminder is written only where there is none yet.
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
        // row it writes is the record that a reminder went out. Nothing else happens here: the
        // consequence of not paying is the per-service expiry armed at issue, not a sweep.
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

        await transaction.CommitAsync(cancellationToken);
        return new OverdueOutcome(reminded);
    }
}
