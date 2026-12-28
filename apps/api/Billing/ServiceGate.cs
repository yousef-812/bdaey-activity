using System.Text.Json;
using Npgsql;

namespace Bdaey.Api.Billing;

/// <summary>
/// The service gate: a module answers only when the platform has granted that service to the
/// shop the host resolved, and only while that grant has not expired. It sits after
/// authorization, so an unauthenticated request still gets its 401 first, and it names the
/// service in the response so a shop can tell its owner what to ask for.
///
/// Expiry is per service. The gate reads one entitlement row and answers three ways:
/// granted and in time passes; no row or revoked is `service_disabled`; a row whose grace has
/// run out is `service_expired`, with the date it ran out. The one query and the one decision
/// are here, so no handler has to remember to check, and a service the platform has not
/// granted is refused even though its code exists.
///
/// A module's path is what decides its service. The list is explicit rather than derived from
/// a route group, because a new module must opt in here: a module nobody listed would answer
/// with no grant at all, which is exactly what the gate exists to prevent.
/// </summary>
public sealed class ServiceGateMiddleware
{
    /// <summary>
    /// The Facebook page and campaigns module's paths. The module is not built yet; the entry
    /// is here so that the first handler it gains is gated by default rather than by memory.
    /// </summary>
    public const string FacebookPath = "/api/facebook";

    private static readonly (string Prefix, string Service)[] Modules =
    [
        (Catalog.CatalogEndpoints.CategoriesPath, ServiceCodes.Catalog),
        (Catalog.CatalogEndpoints.ProductsPath, ServiceCodes.Catalog),
        (Catalog.CatalogEndpoints.VariantsPath, ServiceCodes.Catalog),
        (Catalog.CatalogEndpoints.ImportPath, ServiceCodes.Catalog),
        (Inventory.InventoryEndpoints.BranchesPath, ServiceCodes.Inventory),
        (Inventory.InventoryEndpoints.StockPath, ServiceCodes.Inventory),
        (Inventory.InventoryEndpoints.ReceiptsPath, ServiceCodes.Inventory),
        (Inventory.InventoryEndpoints.AdjustmentsPath, ServiceCodes.Inventory),
        (Inventory.InventoryEndpoints.TransfersPath, ServiceCodes.Inventory),
        (Inventory.InventoryEndpoints.CountsPath, ServiceCodes.Inventory),
        (Storefront.StorefrontEndpoints.StorePath, ServiceCodes.Storefront),
        (Storefront.StorefrontEndpoints.OrdersPath, ServiceCodes.Storefront),
        (Storefront.StorefrontEndpoints.SettingsPath, ServiceCodes.Storefront),
        (FacebookPath, ServiceCodes.Facebook),
    ];

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly RequestDelegate _next;

    public ServiceGateMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(
        HttpContext context,
        Tenancy.TenantSession session,
        Tenancy.TenantDb db,
        Platform.PlatformHostSettings platformSettings,
        TimeProvider clock)
    {
        if (Platform.PlatformHost.IsPlatformRequest(context, platformSettings.Host))
        {
            await _next(context);
            return;
        }

        var service = ServiceFor(context.Request.Path);
        if (service is null || !session.IsResolved)
        {
            await _next(context);
            return;
        }

        var tenantId = session.TenantId;
        var row = await db.InTenantAsync(
            async (connection, transaction, cancellationToken) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    select state, expires_at, quantity
                    from entitlements
                    where tenant_id = @tenant and service_code = @service
                    """;
                command.Parameters.AddWithValue("@tenant", tenantId);
                command.Parameters.AddWithValue("@service", service);

                await using var reader = await command.ExecuteReaderAsync(cancellationToken);
                if (!await reader.ReadAsync(cancellationToken))
                {
                    return null;
                }

                return new EntitlementView(
                    service,
                    reader.GetInt32(2),
                    reader.GetString(0),
                    null,
                    reader.IsDBNull(1) ? null : reader.GetDateTime(1),
                    null);
            },
            context.RequestAborted);

        var now = clock.GetUtcNow().UtcDateTime;
        var check = EntitlementCheck.For(row, service, now);
        if (check.Decision != EntitlementDecision.Allowed)
        {
            context.Response.Clear();
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            context.Response.ContentType = "application/json";

            // Two shapes, written separately: an expired service says when it ran out, a
            // service that was never granted has no date to give.
            var body = check.Decision == EntitlementDecision.Expired
                ? JsonSerializer.Serialize(new { error = "service_expired", service, expiresAt = check.ExpiresAt }, Json)
                : JsonSerializer.Serialize(new { error = "service_disabled", service }, Json);

            await context.Response.WriteAsync(body);
            return;
        }

        await _next(context);
    }

    /// <summary>
    /// The service whose module owns this path, or null when the path is not a module. A
    /// segment match, so /api/products and /api/products/123 are the same module and
    /// /api/products-export is not.
    /// </summary>
    private static string? ServiceFor(PathString path)
    {
        foreach (var (prefix, service) in Modules)
        {
            if (path.StartsWithSegments(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return service;
            }
        }

        return null;
    }
}
