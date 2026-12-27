using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;

namespace Bdaey.Api.Identity;

/// <summary>The permission names this build knows. They are strings, not rows.</summary>
public static class Permissions
{
    public const string UsersRead = "users:read";

    public const string UsersWrite = "users:write";

    public const string AuditRead = "audit:read";

    /// <summary>See what the shop sells. Every role has it.</summary>
    public const string CatalogRead = Catalog.CatalogPermissions.Read;

    /// <summary>Create, change and archive products, variants and categories. Owner only.</summary>
    public const string CatalogManage = Catalog.CatalogPermissions.Manage;

    /// <summary>What a product costs the shop. Owner only, and separate from managing it.</summary>
    public const string CatalogCost = Catalog.CatalogPermissions.Cost;

    /// <summary>See what is on the shelf. Every role has it.</summary>
    public const string InventoryRead = Inventory.InventoryPermissions.Read;

    /// <summary>Branches, receipts, transfers, counts and reservations. Owner only.</summary>
    public const string InventoryManage = Inventory.InventoryPermissions.Manage;

    /// <summary>Writing stock off by hand. Owner only, and separate from managing it.</summary>
    public const string InventoryAdjust = Inventory.InventoryPermissions.Adjust;

    /// <summary>See the orders waiting. Every role has it.</summary>
    public const string OrdersRead = Storefront.StorefrontPermissions.OrdersRead;

    /// <summary>Confirm, ship, deliver, return and cancel. The owner and the cashier.</summary>
    public const string OrdersManage = Storefront.StorefrontPermissions.OrdersManage;

    /// <summary>The shop's face, its delivery fees and its blocklist. Owner only.</summary>
    public const string StoreManage = Storefront.StorefrontPermissions.StoreManage;

    /// <summary>A shop's own account: its services, its invoices, its usage and its tickets. Owner only.</summary>
    public const string AccountRead = "account:read";
}

/// <summary>
/// The fixed role to permission map. It lives in code on purpose: a permission change is
/// a reviewed code change and a deployment, never a row somebody can edit, and the same
/// build always answers the same way for the same role.
///
/// cashier and orders carry no administrative permission today; the POS and orders
/// stations add theirs here, with their endpoints.
/// </summary>
public static class RolePermissions
{
    private static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> Map =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            [Roles.Owner] =
            [
                Permissions.UsersRead, Permissions.UsersWrite, Permissions.AuditRead,
                Permissions.CatalogRead, Permissions.CatalogManage, Permissions.CatalogCost,
                Permissions.InventoryRead, Permissions.InventoryManage, Permissions.InventoryAdjust,
                Permissions.OrdersRead, Permissions.OrdersManage, Permissions.StoreManage, Permissions.AccountRead,
            ],
            [Roles.Cashier] = [Permissions.CatalogRead, Permissions.InventoryRead, Permissions.OrdersRead, Permissions.OrdersManage],
            [Roles.Orders] = [Permissions.CatalogRead, Permissions.InventoryRead, Permissions.OrdersRead],
        };

    /// <summary>Every permission the role grants. Unknown roles grant nothing.</summary>
    public static IReadOnlyList<string> For(string? role) =>
        role is not null && Map.TryGetValue(role, out var permissions) ? permissions : [];

    public static bool Allows(string? role, string permission) =>
        For(role).Contains(permission, StringComparer.Ordinal);
}

/// <summary>An endpoint requires a named permission from <see cref="Permissions"/>.</summary>
public sealed class PermissionRequirement(string permission) : IAuthorizationRequirement
{
    public string Permission { get; } = permission;
}

/// <summary>
/// Grants the requirement when the caller's role carries that permission in the fixed map.
/// The role comes from the session lookup, which reads it from the user row on every
/// request, so a role change takes effect on the very next request.
/// </summary>
public sealed class PermissionAuthorizationHandler : AuthorizationHandler<PermissionRequirement>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        PermissionRequirement requirement)
    {
        var role = context.User.FindFirst(ClaimTypes.Role)?.Value;
        if (RolePermissions.Allows(role, requirement.Permission))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
