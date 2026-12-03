namespace SchoolOS.Domain.Communication;

/// <summary>Who an announcement is addressed to (docs/requirements.md §4.10).</summary>
public enum AnnouncementAudience
{
    All = 0,
    Staff = 1,
    Parents = 2,
    Students = 3
}

/// <summary>
/// A school announcement with bilingual content and optional grade/section narrowing.
/// Publish windows control when the portal shows it; drafts stay staff-only.
/// </summary>
public sealed class Announcement
{
    public Guid Id { get; set; }

    public string TitleEn { get; set; } = string.Empty;

    public string TitleAr { get; set; } = string.Empty;

    public string BodyEn { get; set; } = string.Empty;

    public string BodyAr { get; set; } = string.Empty;

    public AnnouncementAudience Audience { get; set; } = AnnouncementAudience.All;

    /// <summary>Optional grade filter; null means every grade.</summary>
    public Guid? GradeLevelId { get; set; }

    /// <summary>Optional section filter; requires <see cref="GradeLevelId"/>.</summary>
    public Guid? ClassSectionId { get; set; }

    public DateTimeOffset? PublishAt { get; set; }

    public DateTimeOffset? ExpiresAt { get; set; }

    public Guid CreatedByUserId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public bool IsPublished { get; set; }

    public bool IsVisibleAt(DateTimeOffset now) =>
        IsPublished
        && (PublishAt is null || PublishAt <= now)
        && (ExpiresAt is null || ExpiresAt > now);
}

/// <summary>Delivery channels for a notification (Q5: SMTP email now, SMS later).</summary>
public enum NotificationChannel
{
    InApp = 0,
    Email = 1
}

/// <summary>Events that produce notifications (docs/requirements.md Q5 default).</summary>
public enum NotificationKind
{
    Absence = 0,
    GradePublished = 1,
    InvoiceIssued = 2,
    PaymentReceived = 3,
    Announcement = 4
}

/// <summary>
/// An in-app notification for one user. Rows are created by the outbox dispatcher so the
/// originating transaction never depends on delivery (docs/requirements.md §4.10).
/// </summary>
public sealed class Notification
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public NotificationKind Kind { get; set; }

    public string TitleEn { get; set; } = string.Empty;

    public string TitleAr { get; set; } = string.Empty;

    public string BodyEn { get; set; } = string.Empty;

    public string BodyAr { get; set; } = string.Empty;

    /// <summary>Optional portal deep link (e.g. /invoices/{id}).</summary>
    public string? LinkPath { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? ReadAt { get; set; }
}

/// <summary>Per-user channel opt-outs, defaulting to everything enabled (Q5).</summary>
public sealed class NotificationPreference
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    /// <summary>"en" or "ar" — selects which body an outbound email carries (Q5).</summary>
    public string PreferredLocale { get; set; } = "en";

    public bool EmailEnabled { get; set; } = true;

    public bool InAppEnabled { get; set; } = true;

    /// <summary>Absence alerts default on: they are the reason parents register a portal account.</summary>
    public bool AbsenceAlerts { get; set; } = true;

    public bool GradeAlerts { get; set; } = true;

    public bool FinanceAlerts { get; set; } = true;

    public bool AnnouncementAlerts { get; set; } = true;
}

/// <summary>Outbox row state; dead letters stay queryable for operators.</summary>
public enum OutboxMessageStatus
{
    Pending = 0,
    Processing = 1,
    Sent = 2,
    Failed = 3,
    DeadLettered = 4
}

/// <summary>
/// Transactional outbox row (docs/requirements.md §4.10). Written in the same transaction as
/// the triggering change; the background dispatcher delivers it, retrying with backoff so a
/// mail outage never rolls back an academic or financial operation.
/// </summary>
public sealed class OutboxMessage
{
    public Guid Id { get; set; }

    public NotificationChannel Channel { get; set; } = NotificationChannel.Email;

    /// <summary>Recipient email address (email channel): never logged or audited.</summary>
    public string? RecipientAddress { get; set; }

    public Guid? RecipientUserId { get; set; }

    public string SubjectEn { get; set; } = string.Empty;

    public string SubjectAr { get; set; } = string.Empty;

    public string BodyEn { get; set; } = string.Empty;

    public string BodyAr { get; set; } = string.Empty;

    public string? LinkPath { get; set; }

    /// <summary>"en" or "ar" — which stored body the dispatcher sends.</summary>
    public string PreferredLocale { get; set; } = "en";

    public OutboxMessageStatus Status { get; set; } = OutboxMessageStatus.Pending;

    public int Attempts { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset NextAttemptAt { get; set; }

    public DateTimeOffset? SentAt { get; set; }

    /// <summary>Last failure category (never contains message bodies or addresses).</summary>
    public string? LastError { get; set; }
}
