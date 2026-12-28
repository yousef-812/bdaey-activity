namespace Bdaey.Api.Billing;

/// <summary>
/// One service a shop may use, until when, and how much of it. Tenant table under row level
/// security: the application role reads it and nothing else writes it, so a shop cannot grant
/// itself a service.
///
/// Expiry is per service, not per tenant: a shop can be paid up on the storefront and late on
/// the branches. <see cref="ExpiresAt"/> and <see cref="GraceDays"/> are frozen when the period
/// they belong to is billed, so a later change to the commercial terms moves the next period
/// and never the one already issued.
/// </summary>
public class Entitlement
{
    public Guid TenantId { get; set; }

    /// <summary>A code from <see cref="ServiceCodes"/>. Primary key together with the tenant.</summary>
    public required string ServiceCode { get; set; }

    /// <summary>
    /// How many of the thing the shop may have: 1 for a service that is on or off, and the
    /// number of offline branches allowed for <see cref="ServiceCodes.Branches"/>.
    /// </summary>
    public int Quantity { get; set; }

    /// <summary>The renewal date this entitlement is paid to. Null when nothing is billed for it.</summary>
    public DateTime? PeriodEnd { get; set; }

    /// <summary>Period end plus the grace days that were in force when that period was billed.</summary>
    public DateTime? ExpiresAt { get; set; }

    /// <summary>The grace that was in force when this period was billed, in days.</summary>
    public int? GraceDays { get; set; }

    /// <summary>granted or revoked.</summary>
    public required string State { get; set; }

    /// <summary>The platform administrator who last granted it.</summary>
    public Guid? GrantedBy { get; set; }

    public DateTime GrantedAt { get; set; }

    public DateTime UpdatedAt { get; set; }
}

/// <summary>The states an entitlement can be in.</summary>
public static class EntitlementStates
{
    /// <summary>The shop may use the service until its expiry, and through its grace after that.</summary>
    public const string Granted = "granted";

    /// <summary>The platform has taken it away. The gate refuses it whatever the dates say.</summary>
    public const string Revoked = "revoked";

    public static readonly string[] All = [Granted, Revoked];

    public static bool IsValid(string? state) =>
        state is not null && All.Contains(state, StringComparer.Ordinal);
}

/// <summary>What the gate decided about one service for one request.</summary>
public enum EntitlementDecision
{
    /// <summary>The service may be used now.</summary>
    Allowed,

    /// <summary>No row, revoked, or never granted: the platform has not given this shop the service.</summary>
    NotGranted,

    /// <summary>Granted, but the grace that came with the period has run out.</summary>
    Expired,
}

/// <summary>What one entitlement row says, as the gate and the account page read it.</summary>
public sealed record EntitlementView(
    string ServiceCode, int Quantity, string State, DateTime? PeriodEnd, DateTime? ExpiresAt, int? GraceDays);

/// <summary>
/// The decision itself, with what a caller needs to explain it: the date the service ran out,
/// and the number granted for a service that is counted rather than on or off.
/// </summary>
public sealed record EntitlementCheck(EntitlementDecision Decision, string ServiceCode, DateTime? ExpiresAt, int Quantity)
{
    public static EntitlementCheck NotGranted(string serviceCode) =>
        new(EntitlementDecision.NotGranted, serviceCode, null, 0);

    public static EntitlementCheck Expired(string serviceCode, DateTime? expiresAt, int quantity) =>
        new(EntitlementDecision.Expired, serviceCode, expiresAt, quantity);

    public static EntitlementCheck Allowed(string serviceCode, DateTime? expiresAt, int quantity) =>
        new(EntitlementDecision.Allowed, serviceCode, expiresAt, quantity);

    /// <summary>
    /// The rule in one place, so the gate and any later caller cannot drift apart: revoked is
    /// not granted, and an expiry in the past is expired. A null expiry means the platform
    /// granted it with no period, which does not expire.
    /// </summary>
    public static EntitlementCheck For(EntitlementView? row, string serviceCode, DateTime nowUtc)
    {
        if (row is null || !string.Equals(row.State, EntitlementStates.Granted, StringComparison.Ordinal))
        {
            return NotGranted(serviceCode);
        }

        if (row.ExpiresAt is { } expiresAt && expiresAt <= nowUtc)
        {
            return Expired(serviceCode, expiresAt, row.Quantity);
        }

        return Allowed(serviceCode, row.ExpiresAt, row.Quantity);
    }
}
