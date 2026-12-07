using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SchoolOS.Domain.Audit;

namespace SchoolOS.Infrastructure.Persistence.Configurations;

/// <summary>
/// <c>audit.audit_logs</c> (docs/database-design.md §11): append-only trail written by
/// <see cref="AuditWriter"/>. Indexes match the documented query patterns — by entity, by
/// actor, and by time.
/// </summary>
public sealed class AuditLogEntryConfiguration : IEntityTypeConfiguration<AuditLogEntry>
{
    public void Configure(EntityTypeBuilder<AuditLogEntry> builder)
    {
        builder.ToTable("audit_logs", AppModuleSchemas.Audit);

        builder.HasKey(entry => entry.Id);

        builder.Property(entry => entry.ActorDisplay).HasMaxLength(200);
        builder.Property(entry => entry.Action).HasMaxLength(20).IsRequired();
        builder.Property(entry => entry.Module).HasMaxLength(50).IsRequired();
        builder.Property(entry => entry.EntityType).HasMaxLength(100).IsRequired();
        builder.Property(entry => entry.EntityId).HasMaxLength(100).IsRequired();
        builder.Property(entry => entry.Changes).HasColumnType("jsonb").IsRequired();
        builder.Property(entry => entry.IpAddress).HasMaxLength(64);
        builder.Property(entry => entry.CorrelationId).HasMaxLength(100);

        builder.HasIndex(entry => new { entry.EntityType, entry.EntityId, entry.CreatedAt })
            .HasDatabaseName("ix_audit_logs_entity");

        builder.HasIndex(entry => new { entry.ActorUserId, entry.CreatedAt })
            .HasDatabaseName("ix_audit_logs_actor");

        builder.HasIndex(entry => entry.CreatedAt)
            .HasDatabaseName("ix_audit_logs_created");

        // The audit explorer filters by module and by action too, not only by entity or actor
        // (M9; indexes match the query patterns actually exposed by /api/audit).
        builder.HasIndex(entry => new { entry.Module, entry.CreatedAt })
            .HasDatabaseName("ix_audit_logs_module");

        builder.HasIndex(entry => new { entry.Action, entry.CreatedAt })
            .HasDatabaseName("ix_audit_logs_action");
    }
}
