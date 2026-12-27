namespace Bdaey.Api.Identity;

/// <summary>
/// One sensitive action, written in the same transaction as the change it describes, so
/// the trail can never describe a change that did not happen, or miss one that did.
///
/// audit_logs has ENABLE + FORCE row level security and the policy audit_logs_isolation,
/// created by the AddUserAdministration migration. bdaey_app holds SELECT and INSERT
/// only: no UPDATE, no DELETE, so the application cannot rewrite or erase the trail.
/// </summary>
public class AuditLog
{
    public Guid TenantId { get; set; }

    public Guid Id { get; set; }

    /// <summary>Who did it. Null when no user did (nothing writes that today).</summary>
    public Guid? ActorUserId { get; set; }

    /// <summary>One of <see cref="AuditActions"/>.</summary>
    public required string Action { get; set; }

    /// <summary>One of <see cref="AuditTargets"/>.</summary>
    public required string TargetType { get; set; }

    public Guid? TargetId { get; set; }

    /// <summary>What changed, as jsonb. Never a password or a hash.</summary>
    public required string Details { get; set; }

    public DateTime CreatedAt { get; set; }
}
