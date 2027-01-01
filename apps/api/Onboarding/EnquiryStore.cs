using Npgsql;

namespace Bdaey.Api.Onboarding;

/// <summary>
/// Enquiries: what the signup form stores, and what the platform screen reads back.
///
/// The whole submission is one transaction on the platform connection: the coupon's use is
/// spent and the enquiry is written in the same commit, so a submission that is refused
/// (a bad phone number, a name left empty, a coupon that will not work) costs the person
/// nothing and leaves no row behind. The coupon's percentage is copied onto the enquiry, so
/// what was promised cannot drift when the coupon is later used up or edited.
/// </summary>
public sealed class EnquiryStore
{
    private readonly IConfiguration _configuration;
    private readonly CouponStore _coupons;

    public EnquiryStore(IConfiguration configuration, CouponStore coupons)
    {
        _configuration = configuration;
        _coupons = coupons;
    }

    /// <summary>
    /// Stores one enquiry. A coupon that cannot be redeemed refuses the submission and says
    /// why, rather than quietly dropping the discount the person was promised.
    /// </summary>
    public async Task<EnquiryOutcome> SubmitAsync(
        string? shopName,
        string? ownerName,
        string? phone,
        string? couponCode,
        CancellationToken cancellationToken)
    {
        if (EnquiryRules.ValidateShopName(shopName) is { } shopProblem)
        {
            return new EnquiryOutcome(false, null, shopProblem);
        }

        if (EnquiryRules.ValidateOwnerName(ownerName) is { } ownerProblem)
        {
            return new EnquiryOutcome(false, null, ownerProblem);
        }

        var normalizedPhone = EnquiryRules.NormalizePhone(phone);
        if (!EnquiryRules.IsValidPhone(normalizedPhone))
        {
            return new EnquiryOutcome(false, null, EnquiryRules.PhoneMessage);
        }

        var code = CouponRules.NormalizeCode(couponCode);
        var trimmedShop = shopName!.Trim();
        var trimmedOwner = ownerName!.Trim();

        var connectionString = _configuration.GetConnectionString("Platform");
        if (string.IsNullOrEmpty(connectionString))
        {
            throw new InvalidOperationException("Connection string 'Platform' is not configured.");
        }

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = (NpgsqlTransaction)await connection.BeginTransactionAsync(cancellationToken);

        int? discountPercent = null;
        if (code.Length > 0)
        {
            // The use is spent here, in this transaction: it commits with the enquiry or not at
            // all, and it is the only place a use is spent.
            var redeemed = await _coupons.RedeemInAsync(connection, transaction, code, cancellationToken);
            if (redeemed is null)
            {
                var reason = await _coupons.DescribeAsync(connection, transaction, code, cancellationToken);
                await transaction.RollbackAsync(cancellationToken);
                return new EnquiryOutcome(false, null, reason ?? CouponRules.UnknownMessage);
            }

            discountPercent = redeemed.DiscountPercent;
        }

        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            insert into enquiries (shop_name, owner_name, phone, coupon_code, discount_percent)
            values (@shopName, @ownerName, @phone, @couponCode, @discountPercent)
            returning id, status, created_at
            """;
        command.Parameters.AddWithValue("@shopName", trimmedShop);
        command.Parameters.AddWithValue("@ownerName", trimmedOwner);
        command.Parameters.AddWithValue("@phone", normalizedPhone);
        command.Parameters.AddWithValue("@couponCode", code.Length > 0 ? code : DBNull.Value);
        command.Parameters.AddWithValue("@discountPercent", (object?)discountPercent ?? DBNull.Value);

        Guid id;
        string status;
        DateTime createdAt;
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            await reader.ReadAsync(cancellationToken);
            id = reader.GetGuid(0);
            status = reader.GetString(1);
            createdAt = reader.GetDateTime(2);
        }

        await transaction.CommitAsync(cancellationToken);

        return new EnquiryOutcome(
            true,
            new EnquiryView(
                id, trimmedShop, trimmedOwner, normalizedPhone,
                code.Length > 0 ? code : null, discountPercent, status, createdAt),
            null);
    }

    /// <summary>The list the platform screen reads: newest first, and the ones nobody called yet are just as visible.</summary>
    public async Task<List<EnquiryView>> ListAsync(int limit, int offset, CancellationToken cancellationToken)
    {
        var connectionString = _configuration.GetConnectionString("Platform");
        if (string.IsNullOrEmpty(connectionString))
        {
            throw new InvalidOperationException("Connection string 'Platform' is not configured.");
        }

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            select id, shop_name, owner_name, phone, coupon_code, discount_percent, status, created_at
            from enquiries
            order by created_at desc, id desc
            limit @limit offset @offset
            """;
        command.Parameters.AddWithValue("@limit", Math.Clamp(limit, 1, 200));
        command.Parameters.AddWithValue("@offset", Math.Max(offset, 0));

        var rows = new List<EnquiryView>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new EnquiryView(
                reader.GetGuid(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetInt32(5),
                reader.GetString(6),
                reader.GetDateTime(7)));
        }

        return rows;
    }
}
