namespace Bdaey.Api.Tenancy;

/// <summary>A tenant (a shop or an organisation). Platform-level table, no RLS.</summary>
public class Tenant
{
    public Guid Id { get; set; }

    public required string Name { get; set; }

    /// <summary>
    /// active or suspended. Only active is served today; all other statuses
    /// receive 403. Free, read_only and cancelled are not implemented; read_only
    /// is planned to allow reads rather than block access.
    /// </summary>
    public required string Status { get; set; }

    public DateTime CreatedAt { get; set; }
}
