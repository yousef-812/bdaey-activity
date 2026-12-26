using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Bdaey.Api.Tenancy;

/// <summary>
/// Tenant-scoped probe endpoints. They exist so tenant isolation can be tested
/// end to end; real module endpoints follow the same pattern: the tenant always
/// comes from <see cref="ITenantContext"/>, never from the request payload.
///
/// The read endpoint goes through <see cref="TenantDb"/>, so the request holds nothing
/// while its response is written. The write endpoint runs inside the request's own
/// transaction, which <see cref="TenantMiddleware"/> commits before the response
/// leaves.
/// </summary>
public static class TenancyEndpoints
{
    /// <summary>Rows a list endpoint returns when the client does not ask for a size.</summary>
    private const int DefaultPageSize = 50;

    /// <summary>
    /// The most a client can ask for. A list endpoint never returns an unbounded result:
    /// a tenant's data grows without limit and the response would grow with it.
    /// </summary>
    private const int MaxPageSize = 200;

    /// <summary>
    /// Maps the tenant probe endpoints. <c>/me</c> is anonymous: it reports which
    /// tenant the Host resolved to and nothing else, and CI depends on it to prove
    /// tenant routing. The <c>/settings</c> endpoints are tenant data and need a
    /// session like every other endpoint (the fallback authorization policy is what
    /// enforces that); they are temporary probes until real module endpoints replace
    /// them, and they are mapped in every environment now that a session gates them.
    /// </summary>
    public static IEndpointRouteBuilder MapTenancyEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/tenancy");

        group.MapGet("/me", (ITenantContext tenant) =>
                Results.Ok(new { tenantId = tenant.TenantId, host = tenant.Host }))
            .AllowAnonymous();

        group.MapGet("/settings", async (
            ITenantContext tenant,
            TenantDb db,
            int? limit,
            int? offset,
            CancellationToken cancellationToken) =>
        {
            // Paged, with a default and a maximum: an unbounded list would let one
            // tenant's data decide how large a response the server builds.
            var pageSize = Math.Clamp(limit ?? DefaultPageSize, 1, MaxPageSize);
            var skip = Math.Max(offset ?? 0, 0);

            // One short READ ONLY transaction, committed before the response is
            // serialized: the request holds no connection while the body is written.
            // RLS already restricts the rows; filtering on the resolved tenant as well
            // keeps the endpoint safe even if a table loses its policy.
            var settings = await db.InTenantAsync(
                (context, ct) => context.TenantSettings
                    .AsNoTracking()
                    .Where(setting => setting.TenantId == tenant.TenantId)
                    .OrderBy(setting => setting.Key)
                    .Skip(skip)
                    .Take(pageSize)
                    .ToListAsync(ct),
                cancellationToken);

            return Results.Ok(settings.Select(ToDto).ToList());
        });

        group.MapPost("/settings", async (
            SettingInput input,
            ITenantContext tenant,
            AppDbContext db,
            ILoggerFactory loggerFactory,
            CancellationToken cancellationToken) =>
        {
            if (string.IsNullOrWhiteSpace(input.Key))
            {
                return Results.BadRequest(new { error = "key is required" });
            }

            var setting = new TenantSetting
            {
                TenantId = tenant.TenantId, // from the host, never from the body
                Key = input.Key,
                Value = input.Value.GetRawText(),
            };

            db.TenantSettings.Add(setting);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException exception) when (exception.InnerException is PostgresException
                { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "PK_tenant_settings" })
            {
                loggerFactory.CreateLogger(typeof(TenancyEndpoints).FullName!).LogWarning(
                    "Rejected a duplicate settings key for tenant {TenantId}.", tenant.TenantId);
                return Results.Conflict();
            }

            return Results.Created($"/api/tenancy/settings", ToDto(setting));
        });

        return endpoints;
    }

    private static SettingDto ToDto(TenantSetting setting) =>
        new(setting.Key, JsonSerializer.Deserialize<JsonElement>(setting.Value));

    private sealed record SettingInput(string Key, JsonElement Value);

    private sealed record SettingDto(string Key, JsonElement Value);
}
