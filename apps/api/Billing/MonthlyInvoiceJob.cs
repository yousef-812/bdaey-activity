using System.Text.Json;
using Npgsql;

namespace Bdaey.Api.Billing;

/// <summary>What one run of the monthly job did.</summary>
public sealed record InvoiceRunOutcome(
    DateOnly Month, int Issued, int Skipped, int NothingToBill, IReadOnlyList<string> Numbers);

/// <summary>
/// The monthly invoice: one invoice per shop per month, built from the terms in force and from
/// what the shop actually sold.
///
/// A month is invoiced once. The invoice carries the month it is for, and a second run of the
/// same month finds that row and leaves it alone: an issued invoice is the shop's copy of what
/// it owes, and nothing recomputes it afterwards. The database holds that rule too, on
/// (tenant, month), so two runs that overlap cannot both issue.
///
/// It is scheduled by running it every day rather than on the first of the month: it always
/// bills the month before the one it is in, so a container that is down on the first, or that
/// restarts in the middle of a run, bills the same month on its next pass and issues nothing
/// twice.
///
/// The lines are the commercial shape, not a total: the base subscription, the offline branches
/// beyond the included ones, the Facebook module when it is granted, and the commission on the
/// month's net online sales with the numbers it came from. Every amount comes from the billing
/// version in force for that month, so a change of terms is a new row and never a rewrite.
///
/// The run also arms the grace. Each service the invoice bills gets an expiry of the due date
/// plus that service's grace days, so a shop that does not pay lapses module by module rather
/// than all at once. A confirmed payment moves the period forward and re-arms the grace.
///
/// It runs on the schema owner's connection like the other jobs: nobody's host resolves a tenant
/// for it, and the tables it writes belong to the platform.
/// </summary>
public sealed class InvoiceRunStore
{
    private readonly IConfiguration _configuration;

    public InvoiceRunStore(IConfiguration configuration) => _configuration = configuration;

    public async Task<InvoiceRunOutcome> RunAsync(
        DateOnly month,
        CancellationToken cancellationToken,
        DateTime? dueAt = null)
    {
        var connectionString = _configuration.GetConnectionString("Migrations");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "The monthly invoice run needs the schema owner's connection string; ConnectionStrings:Migrations is not set.");
        }

        var periodMonth = new DateOnly(month.Year, month.Month, 1);

        // The renewal date is the first day after the month being billed, and the expiry is
        // counted from it and never from the due date. A shop invoiced late must not lose a
        // service early, and one invoiced early must not gain days it did not pay for; the due
        // date is when the money is asked for, not what the money buys.
        var periodEnd = periodMonth.AddMonths(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var due = dueAt ?? periodEnd;

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var version = await ReadVersionAsync(connection, transaction, periodMonth, cancellationToken);
        if (version is null)
        {
            throw new InvalidOperationException(
                $"No billing version is in force for {periodMonth:yyyy-MM}; set the terms before running the month.");
        }

        var tenants = new List<Guid>();
        await using (var list = connection.CreateCommand())
        {
            list.Transaction = transaction;
            list.CommandText = "select id from tenants where status in ('active', 'read_only') order by id";
            await using var reader = await list.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                tenants.Add(reader.GetGuid(0));
            }
        }

        var issued = 0;
        var skipped = 0;
        var nothingToBill = 0;
        var numbers = new List<string>();

        foreach (var tenantId in tenants)
        {
            if (await InvoiceExistsAsync(connection, transaction, tenantId, periodMonth, cancellationToken))
            {
                skipped++;
                continue;
            }

            await SetTenantAsync(connection, transaction, tenantId, cancellationToken);

            var entitlements = await ReadEntitlementsAsync(connection, transaction, cancellationToken);
            var subscriptions = await ReadSubscriptionsAsync(connection, transaction, tenantId, cancellationToken);
            var lines = new List<InvoiceLine>();

            if (entitlements.TryGetValue(ServiceCodes.Base, out var baseEntitlement)
                && BaseIsBillable(subscriptions, baseEntitlement, periodEnd))
            {
                lines.Add(new InvoiceLine(
                    $"Base subscription {periodMonth:yyyy-MM}",
                    version.BaseMonthlyPrice,
                    ServiceCodes.Base,
                    JsonSerializer.Serialize(new
                    {
                        month = periodMonth.ToString("yyyy-MM"),
                        kind = "base",
                        cycle = CycleFor(subscriptions, ServiceCodes.Base),
                    })));
            }

            if (entitlements.TryGetValue(ServiceCodes.Branches, out var branches))
            {
                // What the shop runs, not what it may run. The owner grants how many branches a
                // shop may create; this bills the ones it actually has beyond the included two,
                // so a shop with permission for five and two open pays nothing for the three it
                // never opened, and one that opens a third pays for it in that month's invoice.
                var open = await CountOfflineBranchesAsync(connection, transaction, tenantId, cancellationToken);
                var extra = Math.Max(0, open - BillingRules.IncludedOfflineBranches);
                if (extra > 0)
                {
                    lines.Add(new InvoiceLine(
                        $"{extra} offline branch(es) beyond the {BillingRules.IncludedOfflineBranches} included {periodMonth:yyyy-MM}",
                        extra * version.ExtraBranchMonthlyPrice,
                        ServiceCodes.Branches,
                        JsonSerializer.Serialize(new
                        {
                            month = periodMonth.ToString("yyyy-MM"),
                            open,
                            granted = branches.Quantity,
                            included = BillingRules.IncludedOfflineBranches,
                            extra,
                            each = version.ExtraBranchMonthlyPrice,
                        })));
                }
            }

            if (entitlements.ContainsKey(ServiceCodes.Facebook))
            {
                lines.Add(new InvoiceLine(
                    $"Facebook page and campaigns {periodMonth:yyyy-MM}",
                    version.FacebookMonthlyPrice,
                    ServiceCodes.Facebook,
                    JsonSerializer.Serialize(new { month = periodMonth.ToString("yyyy-MM"), kind = "facebook" })));
            }

            var (sales, returns, voids) = await ReadSalesAsync(connection, transaction, periodMonth, cancellationToken);
            if (sales > 0m || returns > 0m || voids > 0m)
            {
                var detail = CommissionRules.Detail(periodMonth, sales, returns, voids, version.CommissionRatePercent);
                if (detail.Amount > 0m)
                {
                    lines.Add(new InvoiceLine(
                        $"Commission on online sales {periodMonth:yyyy-MM}",
                        detail.Amount,
                        ServiceCodes.Storefront,
                        JsonSerializer.Serialize(detail)));
                }
            }

            if (lines.Count == 0)
            {
                nothingToBill++;
                continue;
            }

            var total = lines.Sum(line => line.Amount);
            var number = await NextNumberAsync(connection, transaction, cancellationToken);

            // The (tenant, month) rule is enforced by the database, not only by the check
            // above it: two runs can pass the check together — a restart while the first one
            // is still going, or an operator running the month by hand — and then exactly one
            // of them gets the row. The loser counts as skipped and arms nothing, so the
            // month is still invoiced once and the grace is armed by the run that issued it.
            int inserted;
            await using (var insert = connection.CreateCommand())
            {
                insert.Transaction = transaction;
                insert.CommandText = """
                    insert into invoices (number, subject_tenant_id, lines, total, due_at, status, billing_version_id, period_month)
                    values (@number, @tenant, cast(@lines as jsonb), @total, @due, 'open', @version, @period)
                    on conflict (subject_tenant_id, period_month) where period_month is not null do nothing
                    """;
                insert.Parameters.AddWithValue("@number", number);
                insert.Parameters.AddWithValue("@tenant", tenantId);
                insert.Parameters.AddWithValue("@lines", JsonSerializer.Serialize(lines));
                insert.Parameters.AddWithValue("@total", total);
                insert.Parameters.AddWithValue("@due", due);
                insert.Parameters.AddWithValue("@version", version.Id);
                insert.Parameters.AddWithValue("@period", periodMonth);
                inserted = await insert.ExecuteNonQueryAsync(cancellationToken);
            }

            if (inserted == 0)
            {
                // Another run of this month got there first between the check and the insert.
                skipped++;
                continue;
            }

            // The grace is armed at issue, per service: the due date plus that service's own
            // days. A shop that never pays lapses module by module, and one that pays has its
            // period moved forward by the payment.
            foreach (var serviceCode in lines.Select(line => line.ServiceCode).OfType<string>().Distinct())
            {
                await using var arm = connection.CreateCommand();
                arm.Transaction = transaction;
                arm.CommandText = """
                    update entitlements
                    set period_end = @periodEnd, expires_at = @expiresAt, grace_days = @grace, updated_at = now()
                    where tenant_id = @tenant and service_code = @service
                    """;
                var grace = version.GraceDaysFor(serviceCode);

                // A yearly subscription buys a year: the invoice covers the cycle the shop is on,
                // and the next invoice for that service is the one whose month reaches its end.
                var coveredTo = string.Equals(
                    CycleFor(subscriptions, serviceCode), SubscriptionCycles.Yearly, StringComparison.Ordinal)
                    ? periodEnd.AddYears(1)
                    : periodEnd;

                arm.Parameters.AddWithValue("@tenant", tenantId);
                arm.Parameters.AddWithValue("@service", serviceCode);
                arm.Parameters.AddWithValue("@periodEnd", coveredTo);
                arm.Parameters.AddWithValue("@expiresAt", coveredTo.AddDays(grace));
                arm.Parameters.AddWithValue("@grace", grace);
                await arm.ExecuteNonQueryAsync(cancellationToken);
            }

            issued++;
            numbers.Add(number);
        }

        await transaction.CommitAsync(cancellationToken);
        return new InvoiceRunOutcome(periodMonth, issued, skipped, nothingToBill, numbers);
    }

    /// <summary>
    /// Whether this month's invoice carries the base subscription. Two things can stop it: a
    /// subscription that is no longer active is not billed and is not extended, and a yearly
    /// subscription already paid through the end of this month is billed in the month its year
    /// runs out, not in the eleven before it. A shop with no subscription row at all is the
    /// platform's default monthly sale, which is billed every month as it always was.
    /// </summary>
    private static bool BaseIsBillable(
        Dictionary<string, (string Cycle, string Status)> subscriptions,
        EntitlementView entitlement,
        DateTime periodEnd)
    {
        if (!subscriptions.TryGetValue(ServiceCodes.Base, out var subscription))
        {
            return true;
        }

        if (!string.Equals(subscription.Status, SubscriptionStatuses.Active, StringComparison.Ordinal))
        {
            return false;
        }

        return !string.Equals(subscription.Cycle, SubscriptionCycles.Yearly, StringComparison.Ordinal)
            || entitlement.PeriodEnd is not { } paidThrough
            || paidThrough <= periodEnd;
    }

    /// <summary>The cycle the shop is on for one service: monthly unless a subscription says otherwise.</summary>
    private static string CycleFor(
        Dictionary<string, (string Cycle, string Status)> subscriptions,
        string serviceCode) =>
        subscriptions.TryGetValue(serviceCode, out var subscription) && subscription.Cycle.Length > 0
            ? subscription.Cycle
            : SubscriptionCycles.Monthly;

    /// <summary>
    /// The shop's newest subscription per service. The job bills what the shop is on, so a
    /// cancelled row must be visible here rather than read as "no subscription".
    /// </summary>
    private static async Task<Dictionary<string, (string Cycle, string Status)>> ReadSubscriptionsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid tenantId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            select distinct on (service_code) service_code, cycle, status
            from subscriptions
            where subject_tenant_id = @tenant
            order by service_code, created_at desc
            """;
        command.Parameters.AddWithValue("@tenant", tenantId);

        var rows = new Dictionary<string, (string Cycle, string Status)>(StringComparer.Ordinal);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            rows[reader.GetString(0)] = (reader.GetString(1), reader.GetString(2));
        }

        return rows;
    }

    private static async Task<BillingVersionView?> ReadVersionAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        DateOnly month,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            select id, effective_month, base_monthly_price, commission_rate_percent,
                   extra_branch_monthly_price, facebook_monthly_price,
                   online_grace_days, offline_grace_days, created_by, created_at
            from billing_versions
            where effective_month <= @month
            order by effective_month desc
            limit 1
            """;
        command.Parameters.AddWithValue("@month", month);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new BillingVersionView(
            reader.GetGuid(0),
            reader.GetFieldValue<DateOnly>(1),
            reader.GetDecimal(2),
            reader.GetDecimal(3),
            reader.GetDecimal(4),
            reader.GetDecimal(5),
            reader.GetInt32(6),
            reader.GetInt32(7),
            reader.IsDBNull(8) ? null : reader.GetGuid(8),
            reader.GetDateTime(9));
    }

    private static async Task<bool> InvoiceExistsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid tenantId,
        DateOnly month,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            select exists (select 1 from invoices where subject_tenant_id = @tenant and period_month = @month)
            """;
        command.Parameters.AddWithValue("@tenant", tenantId);
        command.Parameters.AddWithValue("@month", month);
        return (bool)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    /// <summary>
    /// The shop's offline branches that count: the active ones, which are the ones working. The
    /// inventory uses the same rule to decide whether a shop may open another, so a branch the
    /// shop deactivated stops being billed and stops using an allowance at the same moment.
    /// </summary>
    private static async Task<int> CountOfflineBranchesAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid tenantId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            select count(*) from branches
            where tenant_id = @tenantId and is_online = false and is_active
            """;
        command.Parameters.AddWithValue("@tenantId", tenantId);

        var value = await command.ExecuteScalarAsync(cancellationToken);
        return value is long count ? (int)count : 0;
    }

    private static async Task SetTenantAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid tenantId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "select set_config('app.tenant_id', @tid, true)";
        command.Parameters.AddWithValue("@tid", tenantId.ToString());
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<Dictionary<string, EntitlementView>> ReadEntitlementsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            select service_code, quantity, state, period_end, expires_at, grace_days
            from entitlements
            where state = 'granted'
            """;

        var rows = new Dictionary<string, EntitlementView>(StringComparer.Ordinal);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var code = reader.GetString(0);
            rows[code] = new EntitlementView(
                code,
                reader.GetInt32(1),
                reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetDateTime(3),
                reader.IsDBNull(4) ? null : reader.GetDateTime(4),
                reader.IsDBNull(5) ? null : reader.GetInt32(5));
        }

        return rows;
    }

    private static async Task<(decimal Sales, decimal Returns, decimal Voids)> ReadSalesAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        DateOnly month,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            select
              coalesce(sum(case when kind = 'sale' then amount else 0 end), 0),
              coalesce(sum(case when kind = 'return' then amount else 0 end), 0),
              coalesce(sum(case when kind = 'void' then amount else 0 end), 0)
            from sales_ledger
            where occurred_at >= @from and occurred_at < @to
            """;
        var from = month.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        command.Parameters.AddWithValue("@from", from);
        command.Parameters.AddWithValue("@to", from.AddMonths(1));

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        return (reader.GetDecimal(0), reader.GetDecimal(1), reader.GetDecimal(2));
    }

    private static async Task<string> NextNumberAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "select nextval('invoice_number_seq')";
        var value = (long)(await command.ExecuteScalarAsync(cancellationToken))!;
        return $"INV-{value:D6}";
    }
}
