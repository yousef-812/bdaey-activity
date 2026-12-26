namespace Bdaey.Api.Tenancy;

/// <summary>
/// Tenant-scoped key/value settings. Tenant table: TenantId + ENABLE + FORCE
/// ROW LEVEL SECURITY + a policy, see the InitialTenancy migration.
/// </summary>
public class TenantSetting
{
    public Guid TenantId { get; set; }

    public required string Key { get; set; }

    /// <summary>Stored as jsonb; always valid JSON text.</summary>
    public required string Value { get; set; }
}
