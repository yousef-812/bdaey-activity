namespace Bdaey.Api.Billing;

/// <summary>The tenant statuses the platform can put a shop in.</summary>
public static class TenantStatuses
{
    /// <summary>Everything works.</summary>
    public const string Active = "active";

    /// <summary>
    /// Safe methods, the auth routes and the leaving routes only; every other write is refused.
    /// A shop behind on its bill still reads, still signs in, and can still take its data away.
    /// </summary>
    public const string ReadOnly = "read_only";

    /// <summary>
    /// A 403 before any work, except for the auth routes and the leaving routes: a shop we
    /// stopped may still sign in, download its data and ask to be deleted.
    /// </summary>
    public const string Suspended = "suspended";

    /// <summary>The tenant has asked to leave. Treated exactly like suspended; deletion is not automatic.</summary>
    public const string Closed = "closed";

    public static readonly string[] All = [Active, ReadOnly, Suspended, Closed];
}

/// <summary>How often a subscription is billed.</summary>
public static class SubscriptionCycles
{
    public const string Monthly = "monthly";

    public const string Yearly = "yearly";

    public static readonly string[] All = [Monthly, Yearly];
}

public static class SubscriptionStatuses
{
    public const string Active = "active";

    public const string PastDue = "past_due";

    public const string Cancelled = "cancelled";

    public static readonly string[] All = [Active, PastDue, Cancelled];
}

public static class InvoiceStatuses
{
    public const string Open = "open";

    public const string Paid = "paid";

    public const string Void = "void";

    public static readonly string[] All = [Open, Paid, Void];
}

/// <summary>How a tenant pays. The reference is what makes a payment checkable.</summary>
public static class PaymentMethods
{
    public const string Cash = "cash";

    public const string BankTransfer = "bank_transfer";

    public const string Wallet = "wallet";

    public static readonly string[] All = [Cash, BankTransfer, Wallet];

    public static bool IsValid(string? method) => method is not null && All.Contains(method, StringComparer.Ordinal);
}

public static class TicketStatuses
{
    public const string Open = "open";

    public const string Pending = "pending";

    public const string Closed = "closed";

    public static readonly string[] All = [Open, Pending, Closed];
}

public static class TicketAuthors
{
    public const string Tenant = "tenant";

    public const string Platform = "platform";

    public static readonly string[] All = [Tenant, Platform];
}

/// <summary>
/// The service codes the module gate knows. A code is also a row in `services`, so the
/// platform can price it; the gate reads `tenant_services`, so a service the platform has
/// not granted is refused even when the code exists.
/// </summary>
public static class ServiceCodes
{
    /// <summary>The base subscription: the shop's right to run at all, and what the month is invoiced for.</summary>
    public const string Base = "base";

    public const string Catalog = "catalog";

    public const string Inventory = "inventory";

    public const string Storefront = "storefront";

    /// <summary>The offline branch allowance. Its quantity is how many the shop may have.</summary>
    public const string Branches = "branches";

    /// <summary>The Facebook page and campaigns module: sold separately, locked until the platform grants it.</summary>
    public const string Facebook = "facebook";

    public static readonly string[] All = [Base, Catalog, Inventory, Storefront, Branches, Facebook];
}

/// <summary>The numbers the billing rules are built from, in one place so a test can read them.</summary>
public static class BillingRules
{
    /// <summary>
    /// Offline branches that come with the base subscription before any extra is billed. The
    /// granted quantity lives on the entitlement; this is what a shop with no grant row at all
    /// is allowed, so a missing row never means unlimited.
    /// </summary>
    public const int IncludedOfflineBranches = 2;

    /// <summary>Days of inactivity before a tenant is flagged. Flagging never suspends anything.</summary>
    public const int InactivityDays = 60;

    /// <summary>Days after suspension before the tenant may ask for its export.</summary>
    public const int RecoveryDays = 30;

    /// <summary>The share of profit that goes to charity, in thirds: one third.</summary>
    public const int CharityShareOfThirds = 1;

    /// <summary>Everything is stored as numeric(12,2); this is the scale every amount is rounded to.</summary>
    public const int MoneyScale = 2;

    /// <summary>
    /// Splits a profit into the charity share and the owner-and-development share: one
    /// third and two thirds. The owner's share is rounded down to the cent and charity takes
    /// the remainder, so the two parts always add back to the whole and a rounding cent
    /// never disappears or doubles. A month that made nothing splits into nothing: neither
    /// share can be negative, because a share of a loss is a claim on money that was never
    /// made. The consequence is that a year is the sum of its months only to the cent, and a
    /// loss month contributes zero rather than a debt to the next one.
    /// </summary>
    public static (decimal Charity, decimal OwnerAndDevelopment) SplitProfit(decimal profit)
    {
        var rounded = Math.Round(profit, MoneyScale, MidpointRounding.AwayFromZero);
        if (rounded <= 0m)
        {
            return (0m, 0m);
        }

        var owner = Math.Round(rounded * 2m / 3m, MoneyScale, MidpointRounding.ToZero);
        var charity = Math.Round(rounded - owner, MoneyScale);
        return (charity, owner);
    }
}
