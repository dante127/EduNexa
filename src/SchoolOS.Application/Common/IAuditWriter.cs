namespace SchoolOS.Application.Common;

/// <summary>
/// Appends a security event to the audit trail without requiring an entity change
/// (docs/security-plan.md §9). Used for failed logins and forbidden requests, which
/// otherwise leave no trace because no row is written.
/// </summary>
public interface IAuditEventWriter
{
    Task WriteEventAsync(
        string action,
        string entityType,
        string entityId,
        string changes,
        CancellationToken cancellationToken = default);
}
