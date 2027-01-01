namespace Bdaey.Api.Leaving;

/// <summary>
/// A shop telling us it wants to leave: one row per shop that has asked, kept until somebody
/// deals with it.
///
/// It is a platform table, because the platform is who acts on it, and it carries the tenant
/// id so the shop can see its own request. Nothing here deletes anything: a request is a
/// request, and the deletion itself is the owner's decision, made by hand.
/// </summary>
public class DeletionRequest
{
    public Guid Id { get; set; }

    public Guid TenantId { get; set; }

    /// <summary>The user who asked. Kept so the platform knows who to answer.</summary>
    public Guid? RequestedBy { get; set; }

    /// <summary>Why they are leaving, in their own words. Optional.</summary>
    public string? Reason { get; set; }

    /// <summary>pending until somebody has dealt with it; nothing moves it automatically.</summary>
    public string Status { get; set; } = "pending";

    public DateTime CreatedAt { get; set; }
}

/// <summary>A request as the shop's own screen sees it.</summary>
public sealed record DeletionRequestView(Guid Id, string Status, string? Reason, DateTime CreatedAt);

/// <summary>A request as the platform's list sees it, with the shop it belongs to.</summary>
public sealed record PendingDeletionView(
    Guid Id,
    Guid TenantId,
    string TenantName,
    string TenantStatus,
    string? Reason,
    DateTime CreatedAt);
