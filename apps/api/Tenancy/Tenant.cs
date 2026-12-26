namespace Bdaey.Api.Tenancy;

/// <summary>A tenant (a shop or an organisation). Platform-level table, no RLS.</summary>
public class Tenant
{
    public Guid Id { get; set; }

    public required string Name { get; set; }

    /// <summary>free | active | suspended | cancelled</summary>
    public required string Status { get; set; }

    public DateTime CreatedAt { get; set; }
}
