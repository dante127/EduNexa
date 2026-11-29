using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using SchoolOS.Application.Common;
using SchoolOS.Domain.Audit;

namespace SchoolOS.Infrastructure.Persistence;

/// <summary>
/// Builds append-only audit entries from the EF change tracker
/// (docs/security-plan.md §9, docs/database-design.md §11).
///
/// It runs inside <c>SaveChangesAsync</c>, so a use case cannot forget to audit: the entry is
/// committed in the same transaction as the change it describes. Values are recorded as a
/// field-level before/after diff, and secrets are redacted by name.
/// </summary>
internal static class AuditWriter
{
    /// <summary>
    /// Property names whose values must never reach the audit trail
    /// (docs/security-plan.md §9 "Never": passwords, tokens, secrets).
    /// </summary>
    private static readonly string[] RedactedProperties =
    [
        "passwordhash",
        "password",
        "securitystamp",
        "concurrencystamp",
        "tokenhash",
        "refreshtoken",
        "signingkey",
        "apikey",
        "secret"
    ];

    private const string RedactedValue = "[redacted]";

    /// <summary>
    /// Appends one entry per added/modified/deleted entity. Returns the entries so the caller
    /// can add them to the context before the final save.
    /// </summary>
    public static List<AuditLogEntry> Collect(
        DbContext context,
        IAuditContext auditContext,
        DateTimeOffset now)
    {
        var entries = new List<AuditLogEntry>();

        foreach (var entry in context.ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
            {
                continue;
            }

            // The audit table itself is never audited.
            if (entry.Entity is AuditLogEntry)
            {
                continue;
            }

            var entityType = context.Model.FindEntityType(entry.Entity.GetType());
            var tableName = entityType?.GetTableName();
            if (entityType is null || tableName is null)
            {
                continue;
            }

            var changes = BuildChanges(entry);
            if (changes.Count == 0)
            {
                // Nothing observable changed (e.g. only shadow/concurrency fields).
                continue;
            }

            var module = entityType.GetSchema() ?? "unknown";

            entries.Add(new AuditLogEntry
            {
                Id = Guid.NewGuid(),
                ActorUserId = auditContext.ActorUserId,
                ActorDisplay = auditContext.ActorDisplay,
                Action = entry.State switch
                {
                    EntityState.Added => "Added",
                    EntityState.Modified => "Modified",
                    _ => "Deleted"
                },
                Module = module,
                EntityType = entry.Entity.GetType().Name,
                EntityId = ReadPrimaryKey(entry, entityType),
                Changes = JsonSerializer.Serialize(changes),
                IpAddress = auditContext.IpAddress,
                CorrelationId = auditContext.CorrelationId,
                CreatedAt = now
            });
        }

        return entries;
    }

    private static Dictionary<string, object?> BuildChanges(EntityEntry entry)
    {
        var changes = new Dictionary<string, object?>();

        foreach (var property in entry.Properties)
        {
            var name = property.Metadata.Name;

            if (property.Metadata.IsPrimaryKey())
            {
                continue;
            }

            var isRedacted = RedactedProperties.Contains(name.ToLowerInvariant());

            switch (entry.State)
            {
                case EntityState.Added:
                    changes[name] = new { after = isRedacted ? RedactedValue : property.CurrentValue };
                    break;

                case EntityState.Deleted:
                    changes[name] = new { before = isRedacted ? RedactedValue : property.OriginalValue };
                    break;

                default:
                    if (!property.IsModified)
                    {
                        continue;
                    }

                    changes[name] = new
                    {
                        before = isRedacted ? RedactedValue : property.OriginalValue,
                        after = isRedacted ? RedactedValue : property.CurrentValue
                    };
                    break;
            }
        }

        return changes;
    }

    private static string ReadPrimaryKey(EntityEntry entry, Microsoft.EntityFrameworkCore.Metadata.IEntityType entityType)
    {
        var key = entityType.FindPrimaryKey();
        if (key is null)
        {
            return string.Empty;
        }

        var values = key.Properties
            .Select(property => entry.Property(property.Name).CurrentValue?.ToString())
            .Where(value => !string.IsNullOrEmpty(value));

        return string.Join(":", values);
    }
}
