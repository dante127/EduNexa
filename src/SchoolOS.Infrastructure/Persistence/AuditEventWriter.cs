using SchoolOS.Application.Common;
using SchoolOS.Domain.Audit;

namespace SchoolOS.Infrastructure.Persistence;

/// <summary>
/// Appends explicit security events through the same append-only table as change audits
/// (docs/security-plan.md §9). No secrets are accepted: callers pass only codes and IDs.
/// </summary>
public sealed class AuditEventWriter(AppDbContext db, IAuditContext auditContext) : IAuditEventWriter
{
    public async Task WriteEventAsync(
        string action,
        string entityType,
        string entityId,
        string changes,
        CancellationToken cancellationToken = default)
    {
        db.AuditLogs.Add(new AuditLogEntry
        {
            Id = Guid.NewGuid(),
            ActorUserId = auditContext.ActorUserId,
            ActorDisplay = auditContext.ActorDisplay,
            Action = action,
            Module = "identity",
            EntityType = entityType,
            EntityId = entityId,
            Changes = changes,
            IpAddress = auditContext.IpAddress,
            CorrelationId = auditContext.CorrelationId,
            CreatedAt = DateTimeOffset.UtcNow
        });

        await db.SaveChangesAsync(cancellationToken);
    }
}
