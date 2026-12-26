namespace Bdaey.Api.Tenancy;

/// <summary>
/// Tenant-scoped key/value settings. tenant_settings has ENABLE + FORCE row level
/// security and the policy tenant_settings_isolation
/// (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid), both
/// created by the InitialTenancy migration. bdaey_app holds SELECT/INSERT/UPDATE/
/// DELETE here, so that policy is the only thing separating tenants' rows.
/// </summary>
public class TenantSetting
{
    public Guid TenantId { get; set; }

    public required string Key { get; set; }

    /// <summary>Stored as jsonb; always valid JSON text.</summary>
    public required string Value { get; set; }
}
