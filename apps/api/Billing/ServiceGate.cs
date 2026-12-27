using System.Text.Json;

namespace Bdaey.Api.Billing;

/// <summary>
/// The service gate: a module answers only when the platform has granted that service to the
/// shop the host resolved. It sits after authorization, so an unauthenticated request still
/// gets its 401 first, and it names the service in the response so a shop can tell its owner
/// what to ask for.
///
/// A module's path is what decides its service. The list is explicit rather than derived from
/// a route group, because a new module must opt in here: a module nobody listed would answer
/// with no grant at all, which is exactly what the gate exists to prevent.
/// </summary>
public sealed class ServiceGateMiddleware
{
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
    ];

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly RequestDelegate _next;

    public ServiceGateMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(
        HttpContext context,
        Tenancy.TenantSession session,
        Tenancy.TenantDb db,
        Platform.PlatformHostSettings platformSettings)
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
        var enabled = await db.InTenantAsync(
            async (connection, transaction, cancellationToken) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    select enabled from tenant_services
                    where tenant_id = @tenant and service_code = @service
                    """;
                command.Parameters.AddWithValue("@tenant", tenantId);
                command.Parameters.AddWithValue("@service", service);

                var value = await command.ExecuteScalarAsync(cancellationToken);
                // No row means the platform has not granted this service: the gate fails closed.
                return value is bool granted && granted;
            },
            context.RequestAborted);

        if (!enabled)
        {
            context.Response.Clear();
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync(
                JsonSerializer.Serialize(new { error = "service_disabled", service }, Json));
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
