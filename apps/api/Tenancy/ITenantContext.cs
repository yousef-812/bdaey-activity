namespace Bdaey.Api.Tenancy;

/// <summary>
/// The tenant resolved from the request host. Resolved once per request by
/// <see cref="TenantMiddleware"/>; never taken from a body, query string or header.
/// </summary>
public interface ITenantContext
{
    Guid TenantId { get; }

    /// <summary>The lower-cased host name the tenant was resolved from, port removed.</summary>
    string Host { get; }
}
