namespace Bdaey.Api.Identity;

/// <summary>
/// The three roles an account can have, as the database check constraint allows them.
/// A role is the only thing that decides what a user may do; the permissions themselves
/// live in <see cref="RolePermissions"/>, in code, so a role cannot be given powers by
/// editing a row.
/// </summary>
public static class Roles
{
    /// <summary>Owns the shop: manages users and reads the audit trail.</summary>
    public const string Owner = "owner";

    /// <summary>Works the till. No administrative permission today.</summary>
    public const string Cashier = "cashier";

    /// <summary>Handles orders. No administrative permission today.</summary>
    public const string Orders = "orders";

    public static readonly IReadOnlyList<string> All = [Owner, Cashier, Orders];

    public static bool IsValid(string? role) =>
        role is not null && All.Contains(role, StringComparer.Ordinal);
}
