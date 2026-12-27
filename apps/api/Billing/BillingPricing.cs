using System.Security.Claims;
using System.Text.Json;
using Bdaey.Api.Identity;
using Npgsql;

namespace Bdaey.Api.Billing;

/// <summary>
/// One month's price for one service. A price is a row with a month, not a column that gets
/// overwritten: what an invoice was issued at has to stay true after the next price change,
/// and a shop has to be told before it moves.
/// </summary>
public class ServicePrice
{
    public Guid Id { get; set; }

    public required string ServiceCode { get; set; }

    /// <summary>What one month costs in this version. Null when the owner has not priced it.</summary>
    public decimal? MonthlyPrice { get; set; }

    /// <summary>What one year costs in this version. Never derived from the monthly figure.</summary>
    public decimal? YearlyPrice { get; set; }

    /// <summary>The first day of the month this version takes effect. Always the first.</summary>
    public DateOnly EffectiveMonth { get; set; }

    /// <summary>The platform administrator who set it.</summary>
    public Guid? CreatedBy { get; set; }

    public DateTime CreatedAt { get; set; }
}

/// <summary>
/// Something a shop has to be told, shown in its own dashboard. It is a row per tenant, not a
/// broadcast, because the delivery state of each one is a fact we have to be able to show.
/// </summary>
public class Notification
{
    public Guid Id { get; set; }

    public Guid SubjectTenantId { get; set; }

    /// <summary>price_change_announced or price_change_reminder today.</summary>
    public required string Kind { get; set; }

    /// <summary>in_app today. An email channel is another value here, not another rule.</summary>
    public required string Channel { get; set; }

    public string? ServiceCode { get; set; }

    public Guid? PriceVersionId { get; set; }

    public DateOnly? EffectiveMonth { get; set; }

    public required string Body { get; set; }

    public DateTime CreatedAt { get; set; }

    /// <summary>When the shop read it. Null until then.</summary>
    public DateTime? ReadAt { get; set; }
}

/// <summary>The kinds of notice this build knows.</summary>
public static class NotificationKinds
{
    /// <summary>Sent the moment a future price is scheduled.</summary>
    public const string PriceChangeAnnounced = "price_change_announced";

    /// <summary>Sent one month before the effective month.</summary>
    public const string PriceChangeReminder = "price_change_reminder";

    public static readonly string[] All = [PriceChangeAnnounced, PriceChangeReminder];
}

public static class NotificationChannels
{
    /// <summary>The only channel this build has. An email channel is added here later.</summary>
    public const string InApp = "in_app";

    public static readonly string[] All = [InApp];
}

/// <summary>One price version, as the platform and the account pages see it.</summary>
public sealed record PriceVersionView(
    Guid Id, string ServiceCode, decimal? MonthlyPrice, decimal? YearlyPrice,
    DateOnly EffectiveMonth, Guid? CreatedBy, DateTime CreatedAt);

/// <summary>What a price change did: the version, and the notices it queued.</summary>
public sealed record PriceVersionResult(
    PriceVersionOutcome Outcome, PriceVersionView? Version, int Notified, string? Message);

public enum PriceVersionOutcome
{
    Ok,
    Duplicate,
    Past,
    UnknownService,
    Rejected,
}

/// <summary>One notice, as a shop and the platform see it.</summary>
public sealed record NotificationView(
    Guid Id, Guid SubjectTenantId, string Kind, string Channel, string? ServiceCode,
    DateOnly? EffectiveMonth, string Body, DateTime CreatedAt, DateTime? ReadAt);

/// <summary>
/// The price book: the versions of what each service costs, the version in force on a date,
/// and the notices a change sends. Everything here runs on the platform connection, because
/// prices are the platform's and a tenant may only read its own notices.
/// </summary>
public sealed class PriceStore
{
    private readonly Platform.PlatformDb _db;
    private readonly TimeProvider _clock;

    public PriceStore(Platform.PlatformDb db, TimeProvider clock)
    {
        _db = db;
        _clock = clock;
    }

    /// <summary>The month the clock is in, as the first day of it.</summary>
    public DateOnly CurrentMonth()
    {
        var now = _clock.GetUtcNow().UtcDateTime;
        return new DateOnly(now.Year, now.Month, 1);
    }

    /// <summary>
    /// Sets a price for a month. A month that has already started is refused: a price change
    /// that reaches backwards would rewrite what a shop was already told it owed. A version
    /// that already exists for that service and month is refused too, rather than replaced,
    /// so two administrators cannot quietly overwrite each other.
    /// </summary>
    public Task<PriceVersionResult> CreateVersionAsync(
        string serviceCode,
        decimal? monthlyPrice,
        decimal? yearlyPrice,
        DateOnly effectiveMonth,
        Guid? actorAdminId,
        CancellationToken cancellationToken) =>
        _db.WriteAsync(
            async (connection, transaction, ct) =>
            {
                var month = new DateOnly(effectiveMonth.Year, effectiveMonth.Month, 1);
                if (month < CurrentMonth())
                {
                    return new PriceVersionResult(
                        PriceVersionOutcome.Past, null, 0,
                        "an effective month in the past is refused: a price change never reaches backwards");
                }

                // The month we are in has already been invoiced at whatever price was in force
                // when it started, so only a service's very first price may begin in it.
                // Everything after that takes effect next month or later.
                if (month == CurrentMonth())
                {
                    await using var inForce = connection.CreateCommand();
                    inForce.Transaction = transaction;
                    inForce.CommandText =
                        "select exists (select 1 from service_prices where service_code = @code and effective_month <= @month)";
                    inForce.Parameters.AddWithValue("@code", serviceCode);
                    inForce.Parameters.AddWithValue("@month", month);
                    if ((bool)(await inForce.ExecuteScalarAsync(ct))!)
                    {
                        return new PriceVersionResult(
                            PriceVersionOutcome.Past, null, 0,
                            "this service already has a price in force: a change takes effect next month at the earliest");
                    }
                }

                if (monthlyPrice is < 0 || yearlyPrice is < 0)
                {
                    return new PriceVersionResult(
                        PriceVersionOutcome.Rejected, null, 0, "a price cannot be negative");
                }

                await using (var service = connection.CreateCommand())
                {
                    service.Transaction = transaction;
                    service.CommandText = "select 1 from services where code = @code";
                    service.Parameters.AddWithValue("@code", serviceCode);
                    if (await service.ExecuteScalarAsync(ct) is null)
                    {
                        return new PriceVersionResult(
                            PriceVersionOutcome.UnknownService, null, 0, "no such service");
                    }
                }

                Guid id;
                try
                {
                    await using var insert = connection.CreateCommand();
                    insert.Transaction = transaction;
                    insert.CommandText = """
                        insert into service_prices
                            (service_code, monthly_price, yearly_price, effective_month, created_by)
                        values (@code, @monthly, @yearly, @month, @actor)
                        returning id
                        """;
                    insert.Parameters.AddWithValue("@code", serviceCode);
                    insert.Parameters.AddWithValue("@monthly", (object?)monthlyPrice ?? DBNull.Value);
                    insert.Parameters.AddWithValue("@yearly", (object?)yearlyPrice ?? DBNull.Value);
                    insert.Parameters.AddWithValue("@month", month);
                    insert.Parameters.AddWithValue("@actor", (object?)actorAdminId ?? DBNull.Value);
                    id = (Guid)(await insert.ExecuteScalarAsync(ct))!;
                }
                catch (PostgresException exception)
                    when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
                {
                    return new PriceVersionResult(
                        PriceVersionOutcome.Duplicate, null, 0,
                        "that service already has a price for that month");
                }

                var version = new PriceVersionView(
                    id, serviceCode, monthlyPrice, yearlyPrice, month, actorAdminId, _clock.GetUtcNow().UtcDateTime);

                // The notice is part of the change, not a separate errand: a price that moves
                // without the shop being told is the thing this is meant to prevent.
                var notified = await NotifyTenantsAsync(
                    connection, transaction, serviceCode, id, month, monthlyPrice, yearlyPrice,
                    NotificationKinds.PriceChangeAnnounced, ct);

                await AuditAsync(connection, transaction, actorAdminId, "billing.price_scheduled",
                    null, new { serviceCode, monthlyPrice, yearlyPrice, effectiveMonth = month, notified }, ct);

                return new PriceVersionResult(PriceVersionOutcome.Ok, version, notified, null);
            },
            cancellationToken);

    /// <summary>The newest version whose month has started by the given date, or null.</summary>
    public Task<PriceVersionView?> InForceAsync(
        string serviceCode,
        DateOnly onDate,
        CancellationToken cancellationToken) =>
        _db.ReadAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    select id, service_code, monthly_price, yearly_price, effective_month, created_by, created_at
                    from service_prices
                    where service_code = @code and effective_month <= @month
                    order by effective_month desc
                    limit 1
                    """;
                command.Parameters.AddWithValue("@code", serviceCode);
                command.Parameters.AddWithValue("@month", new DateOnly(onDate.Year, onDate.Month, 1));

                await using var reader = await command.ExecuteReaderAsync(ct);
                if (!await reader.ReadAsync(ct))
                {
                    return null;
                }

                return new PriceVersionView(
                    reader.GetGuid(0), reader.GetString(1),
                    reader.IsDBNull(2) ? null : reader.GetDecimal(2),
                    reader.IsDBNull(3) ? null : reader.GetDecimal(3),
                    reader.GetFieldValue<DateOnly>(4),
                    reader.IsDBNull(5) ? null : reader.GetGuid(5),
                    reader.GetDateTime(6));
            },
            cancellationToken);

    public Task<List<PriceVersionView>> ListVersionsAsync(
        string? serviceCode,
        CancellationToken cancellationToken) =>
        _db.ReadAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    select id, service_code, monthly_price, yearly_price, effective_month, created_by, created_at
                    from service_prices
                    where (@code::text is null or service_code = @code::text)
                    order by service_code, effective_month desc
                    limit 200
                    """;
                command.Parameters.AddWithValue("@code", (object?)serviceCode ?? DBNull.Value);

                var rows = new List<PriceVersionView>();
                await using var reader = await command.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    rows.Add(new PriceVersionView(
                        reader.GetGuid(0), reader.GetString(1),
                        reader.IsDBNull(2) ? null : reader.GetDecimal(2),
                        reader.IsDBNull(3) ? null : reader.GetDecimal(3),
                        reader.GetFieldValue<DateOnly>(4),
                        reader.IsDBNull(5) ? null : reader.GetGuid(5),
                        reader.GetDateTime(6)));
                }

                return rows;
            },
            cancellationToken);

    /// <summary>
    /// The reminder: for every version that takes effect next month, one notice per active
    /// tenant, once. The unique index on (tenant, kind, version) is what makes a second run a
    /// no-op rather than a second reminder.
    /// </summary>
    public Task<int> SendRemindersAsync(CancellationToken cancellationToken)
    {
        var nextMonth = CurrentMonth().AddMonths(1);

        return _db.WriteAsync(
            async (connection, transaction, ct) =>
            {
                var versions = new List<(string Code, Guid Id, decimal? Monthly, decimal? Yearly)>();
                await using (var select = connection.CreateCommand())
                {
                    select.Transaction = transaction;
                    select.CommandText = """
                        select id, service_code, monthly_price, yearly_price
                        from service_prices where effective_month = @month
                        """;
                    select.Parameters.AddWithValue("@month", nextMonth);

                    await using var reader = await select.ExecuteReaderAsync(ct);
                    while (await reader.ReadAsync(ct))
                    {
                        versions.Add((
                            reader.GetString(1), reader.GetGuid(0),
                            reader.IsDBNull(2) ? null : reader.GetDecimal(2),
                            reader.IsDBNull(3) ? null : reader.GetDecimal(3)));
                    }
                }

                var sent = 0;
                foreach (var version in versions)
                {
                    sent += await NotifyTenantsAsync(
                        connection, transaction, version.Code, version.Id, nextMonth,
                        version.Monthly, version.Yearly, NotificationKinds.PriceChangeReminder, ct);
                }

                return sent;
            },
            cancellationToken);
    }

    public Task<List<NotificationView>> ListAsync(
        Guid? tenantId,
        string? kind,
        CancellationToken cancellationToken) =>
        _db.ReadAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    select id, subject_tenant_id, kind, channel, service_code, effective_month, body, created_at, read_at
                    from notifications
                    where (@tenant::uuid is null or subject_tenant_id = @tenant::uuid)
                      and (@kind::text is null or kind = @kind::text)
                    order by created_at desc
                    limit 200
                    """;
                command.Parameters.AddWithValue("@tenant", (object?)tenantId ?? DBNull.Value);
                command.Parameters.AddWithValue("@kind", (object?)kind ?? DBNull.Value);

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

    /// <summary>Marks one of a shop's own notices as read. Another shop's id changes nothing.</summary>
    public Task<bool> MarkReadAsync(Guid tenantId, Guid notificationId, CancellationToken cancellationToken) =>
        _db.WriteAsync(
            async (connection, transaction, ct) =>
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
    /// One notice per active tenant for one version, skipped where it already exists. Returns
    /// how many were written, so a caller can tell "nobody to tell" from "already told".
    /// </summary>
    private async Task<int> NotifyTenantsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string serviceCode,
        Guid versionId,
        DateOnly effectiveMonth,
        decimal? monthlyPrice,
        decimal? yearlyPrice,
        string kind,
        CancellationToken cancellationToken)
    {
        var body = kind == NotificationKinds.PriceChangeAnnounced
            ? $"The price of {serviceCode} changes in {effectiveMonth:yyyy-MM}: {Describe(monthlyPrice, yearlyPrice)}. " +
              "Your current price applies until then."
            : $"In one month, {effectiveMonth:yyyy-MM}, the price of {serviceCode} changes to " +
              $"{Describe(monthlyPrice, yearlyPrice)}.";

        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            insert into notifications
                (subject_tenant_id, kind, channel, service_code, price_version_id, effective_month, body)
            select t.id, @kind, 'in_app', @code, @version, @month, @body
            from tenants t
            where t.status = 'active'
            on conflict (subject_tenant_id, kind, price_version_id) do nothing
            """;
        command.Parameters.AddWithValue("@kind", kind);
        command.Parameters.AddWithValue("@code", serviceCode);
        command.Parameters.AddWithValue("@version", versionId);
        command.Parameters.AddWithValue("@month", effectiveMonth);
        command.Parameters.AddWithValue("@body", body);
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static string Describe(decimal? monthly, decimal? yearly)
    {
        var parts = new List<string>();
        if (monthly is { } m)
        {
            parts.Add($"{m:0.00} a month");
        }

        if (yearly is { } y)
        {
            parts.Add($"{y:0.00} a year");
        }

        return parts.Count == 0 ? "no price set" : string.Join(" or ", parts);
    }

    private static async Task AuditAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid? actorAdminId,
        string action,
        Guid? tenantId,
        object details,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            insert into platform_audit_logs (admin_id, action, subject_tenant_id, details)
            values (@actor, @action, @tenant, cast(@details as jsonb))
            """;
        command.Parameters.AddWithValue("@actor", (object?)actorAdminId ?? DBNull.Value);
        command.Parameters.AddWithValue("@action", action);
        command.Parameters.AddWithValue("@tenant", (object?)tenantId ?? DBNull.Value);
        command.Parameters.AddWithValue("@details", JsonSerializer.Serialize(details));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}

/// <summary>
/// The price book over HTTP. Reading is the platform's and the tenant's own account; writing
/// is the platform's alone, and the notice goes out with the write.
/// </summary>
public static class BillingPricingEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static IEndpointRouteBuilder MapBillingPricingEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var platform = endpoints.MapGroup("/api/platform").RequireAuthorization(Platform.PlatformEndpoints.MfaPolicy);

        platform.MapGet("/services/{code}/prices", ListVersionsAsync);
        platform.MapPost("/services/{code}/prices", CreateVersionAsync);
        platform.MapGet("/services/{code}/price", CurrentPriceAsync);
        platform.MapGet("/notifications", ListNotificationsAsync);

        return endpoints;
    }

    private static async Task<IResult> ListVersionsAsync(
        string code, PriceStore store, CancellationToken ct) =>
        Results.Json(await store.ListVersionsAsync(code, ct), Json);

    private static async Task<IResult> CurrentPriceAsync(
        string code, PriceStore store, CancellationToken ct)
    {
        var version = await store.InForceAsync(code, DateOnly.FromDateTime(DateTime.UtcNow), ct);
        return version is null ? Results.NotFound(new { error = "no price in force" }) : Results.Json(version, Json);
    }

    private static async Task<IResult> ListNotificationsAsync(
        Guid? tenantId, string? kind, PriceStore store, CancellationToken ct) =>
        Results.Json(await store.ListAsync(tenantId, kind, ct), Json);

    private static async Task<IResult> CreateVersionAsync(
        string code,
        HttpContext context,
        PriceStore store,
        PriceVersionInput request,
        CancellationToken ct)
    {
        if (!IsJsonContentType(context.Request.ContentType))
        {
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        }

        if (!RequestOrigin.Matches(context.Request))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        if (request.EffectiveYear is not { } year || request.EffectiveMonthOfYear is not { } month
            || month is < 1 or > 12)
        {
            return Results.BadRequest(new { error = "effectiveYear and effectiveMonth (1-12) are required" });
        }

        var effective = new DateOnly(year, month, 1);
        var result = await store.CreateVersionAsync(
            code.Trim(), Money(request.MonthlyPrice), Money(request.YearlyPrice), effective,
            CurrentAdminId(context), ct);

        return result.Outcome switch
        {
            PriceVersionOutcome.Ok => Results.Json(result, Json, statusCode: StatusCodes.Status201Created),
            PriceVersionOutcome.Duplicate => Results.Conflict(new { error = "duplicate_month" }),
            PriceVersionOutcome.Past => Results.BadRequest(new { error = "past_month" }),
            PriceVersionOutcome.UnknownService => Results.NotFound(new { error = "no such service" }),
            _ => Results.BadRequest(new { error = result.Message }),
        };
    }

    private static decimal? Money(decimal? amount) =>
        amount is null ? null : Math.Round(amount.Value, BillingRules.MoneyScale, MidpointRounding.AwayFromZero);

    private static bool IsJsonContentType(string? contentType) =>
        contentType is not null &&
        contentType.Split(';')[0].Trim().Equals("application/json", StringComparison.OrdinalIgnoreCase);

    private static Guid? CurrentAdminId(HttpContext context) =>
        Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    private sealed record PriceVersionInput(decimal? MonthlyPrice, decimal? YearlyPrice, int? EffectiveYear, int? EffectiveMonthOfYear);
}

/// <summary>
/// The reminder job: once a day, one month before a scheduled price takes effect, every
/// active tenant is told again. The notice is written once per tenant and version, so a run
/// that overlaps another writes nothing twice.
/// </summary>
public sealed class PriceNoticeJob
{
    private readonly PriceStore _store;

    public PriceNoticeJob(PriceStore store) => _store = store;

    public Task<int> RunAsync(CancellationToken cancellationToken) => _store.SendRemindersAsync(cancellationToken);
}
