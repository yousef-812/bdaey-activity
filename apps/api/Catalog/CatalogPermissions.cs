namespace Bdaey.Api.Catalog;

/// <summary>
/// The catalog's permissions, in code like every other permission in this build.
///
/// - catalog.read: every role. A cashier has to see what the shop sells.
/// - catalog.manage: the owner only. Prices and products are the shop's money.
/// - catalog.cost: the owner only, and separate from manage on purpose: what a product
///   costs the shop is not part of managing it.
/// </summary>
public static class CatalogPermissions
{
    public const string Read = "catalog:read";

    public const string Manage = "catalog:manage";

    public const string Cost = "catalog:cost";
}

/// <summary>The statuses a product can have.</summary>
public static class ProductStatus
{
    public const string Draft = "draft";

    public const string Active = "active";

    public const string Archived = "archived";

    public static readonly IReadOnlyList<string> All = [Draft, Active, Archived];

    public static bool IsValid(string? status) =>
        status is not null && All.Contains(status, StringComparer.Ordinal);
}
