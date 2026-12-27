using Recruitment.Domain.Common;

namespace Recruitment.Domain.Entities;

/// <summary>
/// An immutable record of a recruiter action, candidate evaluation, or automated activity,
/// kept so the recruitment workflow stays auditable and traceable end to end.
/// </summary>
public class AuditEntry : Entity
{
    public string Actor { get; }
    public string Action { get; }
    public string EntityType { get; }
    public string? EntityId { get; }
    public string? Details { get; }

    public AuditEntry(string actor, string action, string entityType, string? entityId = null, string? details = null)
    {
        Actor = actor;
        Action = action;
        EntityType = entityType;
        EntityId = entityId;
        Details = details;
    }
}
