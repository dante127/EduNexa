using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SchoolOS.Domain.Communication;

namespace SchoolOS.Infrastructure.Persistence.Configurations;

public sealed class AnnouncementConfiguration : IEntityTypeConfiguration<Announcement>
{
    public void Configure(EntityTypeBuilder<Announcement> builder)
    {
        builder.ToTable("announcements", AppModuleSchemas.Communication, table =>
        {
            table.HasCheckConstraint(
                "ck_announcements_audience",
                "audience IN ('All', 'Staff', 'Parents', 'Students')");
            table.HasCheckConstraint(
                "ck_announcements_window",
                "expires_at IS NULL OR publish_at IS NULL OR expires_at > publish_at");
            table.HasCheckConstraint(
                "ck_announcements_section_scope",
                "class_section_id IS NULL OR grade_level_id IS NOT NULL");
        });

        builder.HasKey(announcement => announcement.Id);
        builder.Property(announcement => announcement.Audience)
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();
        builder.Property(announcement => announcement.TitleEn).HasMaxLength(200).IsRequired();
        builder.Property(announcement => announcement.TitleAr).HasMaxLength(200).IsRequired();
        builder.Property(announcement => announcement.BodyEn).HasMaxLength(4000).IsRequired();
        builder.Property(announcement => announcement.BodyAr).HasMaxLength(4000).IsRequired();

        builder.HasIndex(announcement => new { announcement.IsPublished, announcement.PublishAt })
            .HasDatabaseName("ix_announcements_published");
        builder.HasIndex(announcement => new { announcement.Audience, announcement.GradeLevelId })
            .HasDatabaseName("ix_announcements_audience");

        builder.HasOne<Domain.Structure.GradeLevel>()
            .WithMany()
            .HasForeignKey(announcement => announcement.GradeLevelId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Domain.Structure.ClassSection>()
            .WithMany()
            .HasForeignKey(announcement => announcement.ClassSectionId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> builder)
    {
        builder.ToTable("notifications", AppModuleSchemas.Communication, table =>
            table.HasCheckConstraint(
                "ck_notifications_kind",
                "kind IN ('Absence', 'GradePublished', 'InvoiceIssued', 'PaymentReceived', 'Announcement')"));

        builder.HasKey(notification => notification.Id);
        builder.Property(notification => notification.Kind).HasConversion<string>().HasMaxLength(30).IsRequired();
        builder.Property(notification => notification.TitleEn).HasMaxLength(200).IsRequired();
        builder.Property(notification => notification.TitleAr).HasMaxLength(200).IsRequired();
        builder.Property(notification => notification.BodyEn).HasMaxLength(2000).IsRequired();
        builder.Property(notification => notification.BodyAr).HasMaxLength(2000).IsRequired();
        builder.Property(notification => notification.LinkPath).HasMaxLength(300);

        builder.HasIndex(notification => new { notification.UserId, notification.ReadAt })
            .HasDatabaseName("ix_notifications_unread");
        builder.HasIndex(notification => new { notification.UserId, notification.CreatedAt })
            .HasDatabaseName("ix_notifications_timeline");
    }
}

public sealed class NotificationPreferenceConfiguration : IEntityTypeConfiguration<NotificationPreference>
{
    public void Configure(EntityTypeBuilder<NotificationPreference> builder)
    {
        builder.ToTable("notification_preferences", AppModuleSchemas.Communication);
        builder.HasKey(preference => preference.Id);
        builder.HasIndex(preference => preference.UserId).IsUnique().HasDatabaseName("ux_notification_preferences_user");
        builder.Property(preference => preference.PreferredLocale).HasMaxLength(5).IsRequired();
    }
}

public sealed class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    public void Configure(EntityTypeBuilder<OutboxMessage> builder)
    {
        builder.ToTable("outbox_messages", AppModuleSchemas.Communication, table =>
            table.HasCheckConstraint(
                "ck_outbox_messages_status",
                "status IN ('Pending', 'Processing', 'Sent', 'Failed', 'DeadLettered')"));

        builder.HasKey(message => message.Id);
        builder.Property(message => message.Channel).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(message => message.Status).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(message => message.RecipientAddress).HasMaxLength(320);
        builder.Property(message => message.PreferredLocale).HasMaxLength(5).IsRequired();
        builder.Property(message => message.SubjectEn).HasMaxLength(300).IsRequired();
        builder.Property(message => message.SubjectAr).HasMaxLength(300).IsRequired();
        builder.Property(message => message.BodyEn).HasMaxLength(8000).IsRequired();
        builder.Property(message => message.BodyAr).HasMaxLength(8000).IsRequired();
        builder.Property(message => message.LinkPath).HasMaxLength(300);
        builder.Property(message => message.LastError).HasMaxLength(500);

        // Dispatcher polls only what is due; a partial-free plain index keeps the scan cheap.
        builder.HasIndex(message => new { message.Status, message.NextAttemptAt })
            .HasDatabaseName("ix_outbox_messages_due");
    }
}
