namespace SchoolOS.Application.Common;

/// <summary>
/// Ambient information the persistence layer needs when it writes an audit entry but which
/// only the API layer knows (docs/security-plan.md §9: actor, IP, correlation id).
/// Implemented by the API; read inside <c>SaveChangesAsync</c>.
/// </summary>
public interface IAuditContext
{
    Guid? ActorUserId { get; }

    string? ActorDisplay { get; }

    string? IpAddress { get; }

    string? CorrelationId { get; }
}

/// <summary>Used by non-HTTP hosts (migrations, background jobs, tests).</summary>
public sealed class NullAuditContext : IAuditContext
{
    public Guid? ActorUserId => null;

    public string? ActorDisplay => null;

    public string? IpAddress => null;

    public string? CorrelationId => null;
}
