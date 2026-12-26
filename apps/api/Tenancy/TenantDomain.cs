namespace Bdaey.Api.Tenancy;

/// <summary>
/// A host name that maps to a tenant. Platform-level table, no RLS: it is read
/// by <see cref="TenantMiddleware"/> before the tenant is known.
/// </summary>
public class TenantDomain
{
    /// <summary>Lower-cased host name, exact match, no wildcards.</summary>
    public required string Host { get; set; }

    public Guid TenantId { get; set; }

    public DateTime CreatedAt { get; set; }
}
