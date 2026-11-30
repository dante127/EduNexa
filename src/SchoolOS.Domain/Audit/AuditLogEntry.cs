namespace SchoolOS.Domain.Audit;

/// <summary>
/// Append-only audit record (docs/security-plan.md §9, docs/database-design.md §11).
/// Written by the persistence layer for every tracked change; never updated or deleted.
/// <see cref="ActorUserId"/> intentionally has no foreign key so the trail survives user
/// deletion.
/// </summary>
public sealed class AuditLogEntry
{
    public Guid Id { get; set; }

    public Guid? ActorUserId { get; set; }

    /// <summary>Denormalized actor name so the entry stays readable after the user is gone.</summary>
    public string? ActorDisplay { get; set; }

    /// <summary>Added | Modified | Deleted | LoginFailed | AccessDenied.</summary>
    public string Action { get; set; } = string.Empty;

    /// <summary>Module that owns the entity (students, staff, structure, identity, …).</summary>
    public string Module { get; set; } = string.Empty;

    public string EntityType { get; set; } = string.Empty;

    public string EntityId { get; set; } = string.Empty;

    /// <summary>JSON object of redacted field-level before/after values.</summary>
    public string Changes { get; set; } = "{}";

    public string? IpAddress { get; set; }

    public string? CorrelationId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
