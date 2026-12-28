namespace Bdaey.Api.Billing;

/// <summary>
/// The commercial terms, one row per month they take effect. The six numbers move together
/// and every one of them is data: a change is a new row, never an edit, so an invoice issued
/// for a past month can still be explained by the row it was priced from.
/// </summary>
public class BillingVersion
{
    public Guid Id { get; set; }

    /// <summary>The first day of the month this row takes effect.</summary>
    public DateOnly EffectiveMonth { get; set; }

    /// <summary>The base subscription, per month.</summary>
    public decimal BaseMonthlyPrice { get; set; }

    /// <summary>The commission on online sales as a percentage, so 2 means two percent.</summary>
    public decimal CommissionRatePercent { get; set; }

    /// <summary>One offline branch beyond the included ones, per month.</summary>
    public decimal ExtraBranchMonthlyPrice { get; set; }

    /// <summary>The Facebook page and campaigns module, per month.</summary>
    public decimal FacebookMonthlyPrice { get; set; }

    /// <summary>Days after the renewal date before the online shop stops.</summary>
    public int OnlineGraceDays { get; set; }

    /// <summary>Days after the renewal date before the offline branches stop.</summary>
    public int OfflineGraceDays { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTime CreatedAt { get; set; }

    /// <summary>
    /// The grace a service gets, from one place. The online shop is the catalogue, the stock
    /// and the storefront together, because a shop that cannot sell has no use for the other
    /// two; the branches are the counters; the Facebook module has none, by decision.
    /// </summary>
    public int GraceDaysFor(string serviceCode) => serviceCode switch
    {
        ServiceCodes.Branches => OfflineGraceDays,
        ServiceCodes.Facebook => 0,
        _ => OnlineGraceDays,
    };
}

/// <summary>One version, as the platform reads it.</summary>
public sealed record BillingVersionView(
    Guid Id, DateOnly EffectiveMonth, decimal BaseMonthlyPrice, decimal CommissionRatePercent,
    decimal ExtraBranchMonthlyPrice, decimal FacebookMonthlyPrice, int OnlineGraceDays, int OfflineGraceDays,
    Guid? CreatedBy, DateTime CreatedAt)
{
    public int GraceDaysFor(string serviceCode) => serviceCode switch
    {
        ServiceCodes.Branches => OfflineGraceDays,
        ServiceCodes.Facebook => 0,
        _ => OnlineGraceDays,
    };
}

public enum BillingVersionOutcome
{
    Ok,

    /// <summary>The month is not the first of a month, or it is already behind us.</summary>
    InvalidMonth,

    /// <summary>That month already has terms. A version is never overwritten.</summary>
    AlreadyExists,

    /// <summary>One of the six numbers is not a number this platform will bill.</summary>
    InvalidAmount,
}

public sealed record BillingVersionResult(BillingVersionOutcome Outcome, BillingVersionView? Version, string? Message);

/// <summary>
/// Reads and writes the commercial terms. The resolution is the same one the price list uses:
/// the newest row whose month is not after the month being priced, so a row for next month
/// changes nothing today and the old values stay in force until it arrives.
/// </summary>
public sealed class BillingVersionStore
{
    private readonly Platform.PlatformDb _db;
    private readonly TimeProvider _clock;

    public BillingVersionStore(Platform.PlatformDb db, TimeProvider clock)
    {
        _db = db;
        _clock = clock;
    }

    public DateOnly CurrentMonth()
    {
        var today = DateOnly.FromDateTime(_clock.GetUtcNow().UtcDateTime);
        return new DateOnly(today.Year, today.Month, 1);
    }

    /// <summary>The terms in force in the month of <paramref name="onDate"/>, or null when none has been set.</summary>
    public Task<BillingVersionView?> InForceAsync(DateOnly onDate, CancellationToken cancellationToken) =>
        _db.ReadAsync(
            async (connection, transaction, ct) =>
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
                command.Parameters.AddWithValue("@month", new DateOnly(onDate.Year, onDate.Month, 1));

                await using var reader = await command.ExecuteReaderAsync(ct);
                return await reader.ReadAsync(ct) ? Read(reader) : null;
            },
            cancellationToken);

    public Task<BillingVersionView?> ByIdAsync(Guid id, CancellationToken cancellationToken) =>
        _db.ReadAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    select id, effective_month, base_monthly_price, commission_rate_percent,
                           extra_branch_monthly_price, facebook_monthly_price,
                           online_grace_days, offline_grace_days, created_by, created_at
                    from billing_versions
                    where id = @id
                    """;
                command.Parameters.AddWithValue("@id", id);

                await using var reader = await command.ExecuteReaderAsync(ct);
                return await reader.ReadAsync(ct) ? Read(reader) : null;
            },
            cancellationToken);

    public Task<List<BillingVersionView>> ListVersionsAsync(CancellationToken cancellationToken) =>
        _db.ReadAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    select id, effective_month, base_monthly_price, commission_rate_percent,
                           extra_branch_monthly_price, facebook_monthly_price,
                           online_grace_days, offline_grace_days, created_by, created_at
                    from billing_versions
                    order by effective_month desc
                    """;

                var versions = new List<BillingVersionView>();
                await using var reader = await command.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    versions.Add(Read(reader));
                }

                return versions;
            },
            cancellationToken);

    /// <summary>
    /// Writes the terms for one month. A month that already has terms is refused rather than
    /// replaced: the point of a version is that it cannot be changed after it has priced
    /// something. The owner picks the month; the earliest he can pick is the current one, and
    /// anything already invoiced keeps the row it was priced from.
    /// </summary>
    public Task<BillingVersionResult> CreateVersionAsync(
        DateOnly effectiveMonth,
        decimal baseMonthlyPrice,
        decimal commissionRatePercent,
        decimal extraBranchMonthlyPrice,
        decimal facebookMonthlyPrice,
        int onlineGraceDays,
        int offlineGraceDays,
        Guid? createdBy,
        CancellationToken cancellationToken) =>
        _db.WriteAsync(
            async (connection, transaction, ct) =>
            {
                if (effectiveMonth.Day != 1)
                {
                    return new BillingVersionResult(
                        BillingVersionOutcome.InvalidMonth, null, "effectiveMonth must be the first day of a month");
                }

                if (effectiveMonth < CurrentMonth())
                {
                    return new BillingVersionResult(
                        BillingVersionOutcome.InvalidMonth, null, "effectiveMonth must not be before the current month");
                }

                if (baseMonthlyPrice < 0m || commissionRatePercent < 0m || extraBranchMonthlyPrice < 0m
                    || facebookMonthlyPrice < 0m || onlineGraceDays < 0 || offlineGraceDays < 0)
                {
                    return new BillingVersionResult(
                        BillingVersionOutcome.InvalidAmount, null, "no price and no grace may be negative");
                }

                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    insert into billing_versions (
                        effective_month, base_monthly_price, commission_rate_percent,
                        extra_branch_monthly_price, facebook_monthly_price,
                        online_grace_days, offline_grace_days, created_by)
                    values (@month, @base, @rate, @branch, @facebook, @online, @offline, @createdBy)
                    on conflict (effective_month) do nothing
                    returning id, effective_month, base_monthly_price, commission_rate_percent,
                              extra_branch_monthly_price, facebook_monthly_price,
                              online_grace_days, offline_grace_days, created_by, created_at
                    """;
                command.Parameters.AddWithValue("@month", effectiveMonth);
                command.Parameters.AddWithValue("@base", baseMonthlyPrice);
                command.Parameters.AddWithValue("@rate", commissionRatePercent);
                command.Parameters.AddWithValue("@branch", extraBranchMonthlyPrice);
                command.Parameters.AddWithValue("@facebook", facebookMonthlyPrice);
                command.Parameters.AddWithValue("@online", onlineGraceDays);
                command.Parameters.AddWithValue("@offline", offlineGraceDays);
                command.Parameters.AddWithValue("@createdBy", (object?)createdBy ?? DBNull.Value);

                await using var reader = await command.ExecuteReaderAsync(ct);
                if (!await reader.ReadAsync(ct))
                {
                    return new BillingVersionResult(
                        BillingVersionOutcome.AlreadyExists, null, "that month already has terms");
                }

                return new BillingVersionResult(BillingVersionOutcome.Ok, Read(reader), null);
            },
            cancellationToken);

    private static BillingVersionView Read(Npgsql.NpgsqlDataReader reader) =>
        new(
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
