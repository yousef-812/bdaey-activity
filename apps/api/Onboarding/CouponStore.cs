using Npgsql;

namespace Bdaey.Api.Onboarding;

/// <summary>How issuing a coupon ended.</summary>
public enum CouponWriteOutcome
{
    Ok,
    Invalid,
    Conflict,
}

/// <summary>
/// Coupons: issuing them from the platform screen, and redeeming them for a person who is
/// signing up.
///
/// The table is the platform's - the application role has no grant on it - so every call
/// runs on the platform connection, in a transaction of its own. Redemption is one
/// conditional UPDATE: the check and the count are the same statement, so two signups
/// arriving together cannot both take the last use, and the browser's opinion is never
/// consulted. <see cref="RedeemAsync"/> refuses a coupon that is used up or past its last
/// day with a sentence a person can read.
/// </summary>
public sealed class CouponStore
{
    private readonly IConfiguration _configuration;
    private readonly TimeProvider _clock;

    public CouponStore(IConfiguration configuration, TimeProvider clock)
    {
        _configuration = configuration;
        _clock = clock;
    }

    /// <summary>The shop's calendar, which is where "until the 30th" gets its meaning.</summary>
    private DateOnly Today => DateOnly.FromDateTime(_clock.GetLocalNow().DateTime);

    public Task<List<CouponView>> ListAsync(int limit, int offset, CancellationToken cancellationToken) =>
        RunAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    select code, discount_percent, max_uses, used_count, expires_on, created_at, note
                    from coupons
                    order by created_at desc, code
                    limit @limit offset @offset
                    """;
                command.Parameters.AddWithValue("@limit", Math.Clamp(limit, 1, 200));
                command.Parameters.AddWithValue("@offset", Math.Max(offset, 0));

                var today = Today;
                var rows = new List<CouponView>();
                await using var reader = await command.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    var used = reader.GetInt32(3);
                    var max = reader.GetInt32(2);
                    var expires = reader.GetFieldValue<DateOnly>(4);

                    rows.Add(new CouponView(
                        reader.GetString(0),
                        reader.GetInt32(1),
                        max,
                        used,
                        expires,
                        reader.GetDateTime(5),
                        reader.IsDBNull(6) ? null : reader.GetString(6),
                        CouponRules.StateOf(used, max, expires, today)));
                }

                return rows;
            },
            cancellationToken);

    /// <summary>
    /// Issues a coupon. A blank code is generated, because the administrator issuing ten of
    /// them does not want to invent ten codes; a code that is given is normalised, checked
    /// for shape, and refused if it already exists.
    /// </summary>
    public async Task<(CouponWriteOutcome Outcome, CouponView? Coupon, string? Message)> CreateAsync(
        string? code,
        int discountPercent,
        int maxUses,
        DateOnly expiresOn,
        string? note,
        Guid? createdBy,
        CancellationToken cancellationToken)
    {
        if (!CouponRules.IsValidPercent(discountPercent))
        {
            return (CouponWriteOutcome.Invalid, null, CouponRules.PercentMessage);
        }

        if (!CouponRules.IsValidUses(maxUses))
        {
            return (CouponWriteOutcome.Invalid, null, CouponRules.UsesMessage);
        }

        if (!CouponRules.IsValidExpiry(expiresOn, Today))
        {
            return (CouponWriteOutcome.Invalid, null, CouponRules.ExpiryMessage);
        }

        var normalized = CouponRules.NormalizeCode(code);
        if (normalized.Length == 0)
        {
            normalized = CouponRules.GenerateCode();
        }
        else if (!CouponRules.IsValidCode(normalized))
        {
            return (CouponWriteOutcome.Invalid, null, CouponRules.CodeMessage);
        }

        var trimmedNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (trimmedNote is { Length: > 200 })
        {
            trimmedNote = trimmedNote[..200];
        }

        return await RunAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    insert into coupons
                      (code, discount_percent, max_uses, used_count, expires_on, created_by, note)
                    values (@code, @percent, @maxUses, 0, @expiresOn, @createdBy, @note)
                    on conflict (code) do nothing
                    returning created_at
                    """;
                command.Parameters.AddWithValue("@code", normalized);
                command.Parameters.AddWithValue("@percent", discountPercent);
                command.Parameters.AddWithValue("@maxUses", maxUses);
                command.Parameters.AddWithValue("@expiresOn", expiresOn);
                command.Parameters.AddWithValue("@createdBy", (object?)createdBy ?? DBNull.Value);
                command.Parameters.AddWithValue("@note", (object?)trimmedNote ?? DBNull.Value);

                var createdAt = await command.ExecuteScalarAsync(ct);
                if (createdAt is not DateTime created)
                {
                    return (CouponWriteOutcome.Conflict, (CouponView?)null,
                        "That code is already in use. Choose another one.");
                }

                return (CouponWriteOutcome.Ok, new CouponView(
                    normalized, discountPercent, maxUses, 0, expiresOn, created,
                    trimmedNote, CouponRules.StateOf(0, maxUses, expiresOn, Today)), (string?)null);
            },
            cancellationToken);
    }

    /// <summary>
    /// What a coupon is worth right now, without spending a use: the signup form shows the
    /// discount before the person submits, and showing it must not cost them the coupon.
    /// </summary>
    public Task<CouponDecision> CheckAsync(string? code, CancellationToken cancellationToken) =>
        RunAsync(
            async (connection, transaction, ct) =>
            {
                var found = await ReadAsync(connection, transaction, CouponRules.NormalizeCode(code), ct);
                if (found is null)
                {
                    return CouponDecision.No(CouponRules.UnknownMessage);
                }

                var (percent, maxUses, usedCount, expiresOn) = found.Value;
                return Decision(percent, maxUses, usedCount, expiresOn);
            },
            cancellationToken);

    /// <summary>
    /// Spends one use of a coupon, if it has one left and its last day has not passed.
    ///
    /// One statement does the check and the count together: `where used_count &lt; max_uses
    /// and expires_on &gt;= today` is evaluated and applied by the same UPDATE, so the cap
    /// holds when two signups arrive at once. The refusal is a second, read-only look, so
    /// the sentence says why rather than "no".
    /// </summary>
    public Task<CouponDecision> RedeemAsync(string? code, CancellationToken cancellationToken) =>
        RunAsync(
            async (connection, transaction, ct) =>
            {
                var normalized = CouponRules.NormalizeCode(code);
                var redeemed = await RedeemInAsync(connection, transaction, normalized, ct);
                if (redeemed is not null)
                {
                    return redeemed;
                }

                var found = await ReadAsync(connection, transaction, normalized, ct);
                if (found is null)
                {
                    return CouponDecision.No(CouponRules.UnknownMessage);
                }

                var (percent, maxUses, usedCount, expiresOn) = found.Value;
                return Decision(percent, maxUses, usedCount, expiresOn);
            },
            cancellationToken);

    /// <summary>
    /// The redemption itself, on a connection and transaction the caller owns: the signup
    /// enquiry spends its coupon in the same transaction that stores the enquiry, so a
    /// submission that fails to store does not cost the person a use.
    /// Returns null when the coupon could not be redeemed, so the caller can explain why.
    /// </summary>
    public async Task<CouponDecision?> RedeemInAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string? code,
        CancellationToken cancellationToken)
    {
        var normalized = CouponRules.NormalizeCode(code);
        if (normalized.Length == 0)
        {
            return CouponDecision.No(CouponRules.UnknownMessage);
        }

        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            update coupons
            set used_count = used_count + 1
            where code = @code and used_count < max_uses and expires_on >= @today
            returning discount_percent
            """;
        command.Parameters.AddWithValue("@code", normalized);
        command.Parameters.AddWithValue("@today", Today);

        var percent = await command.ExecuteScalarAsync(cancellationToken);
        return percent is int value ? CouponDecision.Yes(value) : null;
    }

    /// <summary>
    /// Why a code cannot be redeemed, on a connection the caller owns: the signup submission
    /// asks this inside its own transaction, so the refusal and the rollback agree.
    /// </summary>
    public async Task<string?> DescribeAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string? code,
        CancellationToken cancellationToken)
    {
        var found = await ReadAsync(connection, transaction, CouponRules.NormalizeCode(code), cancellationToken);
        if (found is null)
        {
            return CouponRules.UnknownMessage;
        }

        var (percent, maxUses, usedCount, expiresOn) = found.Value;
        return Decision(percent, maxUses, usedCount, expiresOn).Message;
    }

    private CouponDecision Decision(int percent, int maxUses, int usedCount, DateOnly expiresOn) =>
        CouponRules.StateOf(usedCount, maxUses, expiresOn, Today) switch
        {
            "used_up" => CouponDecision.No(CouponRules.UsedUpMessage),
            "expired" => CouponDecision.No(CouponRules.ExpiredMessage),
            _ => CouponDecision.Yes(percent),
        };

    private static async Task<(int Percent, int MaxUses, int UsedCount, DateOnly ExpiresOn)?> ReadAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string code,
        CancellationToken cancellationToken)
    {
        if (code.Length == 0)
        {
            return null;
        }

        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            select discount_percent, max_uses, used_count, expires_on
            from coupons
            where code = @code
            """;
        command.Parameters.AddWithValue("@code", code);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return (
            reader.GetInt32(0),
            reader.GetInt32(1),
            reader.GetInt32(2),
            reader.GetFieldValue<DateOnly>(3));
    }

    /// <summary>One transaction on the platform connection, committed before it returns.</summary>
    private async Task<T> RunAsync<T>(
        Func<NpgsqlConnection, NpgsqlTransaction, CancellationToken, Task<T>> work,
        CancellationToken cancellationToken)
    {
        var connectionString = _configuration.GetConnectionString("Platform");
        if (string.IsNullOrEmpty(connectionString))
        {
            throw new InvalidOperationException("Connection string 'Platform' is not configured.");
        }

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = (NpgsqlTransaction)await connection.BeginTransactionAsync(cancellationToken);

        var result = await work(connection, transaction, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }
}
