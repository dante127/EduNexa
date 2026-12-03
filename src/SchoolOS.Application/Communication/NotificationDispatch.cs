using Microsoft.EntityFrameworkCore;
using SchoolOS.Application.Common;
using SchoolOS.Domain.Communication;
using SchoolOS.Domain.Staff;
using SchoolOS.Domain.Students;

namespace SchoolOS.Application.Communication;

/// <summary>
/// Shared helpers for writing notifications and outbox rows. Everything here is enqueue-only:
/// actual delivery happens in the background dispatcher so a mail outage can never fail the
/// academic or financial transaction that triggered the notice (docs/requirements.md §4.10).
/// </summary>
internal static class NotificationDispatch
{
    public static void EnqueueEmails(
        IAppDbContext db,
        IReadOnlyDictionary<Guid, string> addresses,
        NotificationKind kind,
        string subjectEn,
        string subjectAr,
        string bodyEn,
        string bodyAr,
        string? linkPath,
        IReadOnlyDictionary<Guid, string>? locales = null)
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var (userId, address) in addresses)
        {
            var locale = locales is not null && locales.TryGetValue(userId, out var preferred) ? preferred : "en";
            db.OutboxMessages.Add(new OutboxMessage
            {
                Id = Guid.NewGuid(),
                Channel = NotificationChannel.Email,
                RecipientAddress = address,
                RecipientUserId = userId,
                SubjectEn = subjectEn,
                SubjectAr = subjectAr,
                BodyEn = bodyEn,
                BodyAr = bodyAr,
                LinkPath = linkPath,
                PreferredLocale = locale == "ar" ? "ar" : "en",
                Status = OutboxMessageStatus.Pending,
                CreatedAt = now,
                NextAttemptAt = now
            });
        }
    }

    /// <summary>Resolves the email address for each user from guardians, students or staff.</summary>
    public static async Task<Dictionary<Guid, string>> ResolveAddressesAsync(
        IAppDbContext db,
        IReadOnlyCollection<Guid> userIds,
        CancellationToken cancellationToken)
    {
        var result = new Dictionary<Guid, string>();
        if (userIds.Count == 0)
        {
            return result;
        }

        var guardianEmails = await db.Guardians.AsNoTracking()
            .Where(guardian => guardian.UserId != null
                && userIds.Contains(guardian.UserId.Value)
                && guardian.Email != null
                && guardian.Email != "")
            .Select(guardian => new { UserId = guardian.UserId!.Value, guardian.Email })
            .ToListAsync(cancellationToken);

        foreach (var row in guardianEmails)
        {
            result.TryAdd(row.UserId, row.Email!);
        }

        var studentEmails = await db.Students.AsNoTracking()
            .Where(student => student.UserId != null
                && userIds.Contains(student.UserId.Value)
                && student.Email != null
                && student.Email != "")
            .Select(student => new { UserId = student.UserId!.Value, student.Email })
            .ToListAsync(cancellationToken);

        foreach (var row in studentEmails)
        {
            result.TryAdd(row.UserId, row.Email!);
        }

        var staffEmails = await db.StaffMembers.AsNoTracking()
            .Where(member => member.UserId != null
                && userIds.Contains(member.UserId.Value)
                && member.Email != null
                && member.Email != "")
            .Select(member => new { UserId = member.UserId!.Value, member.Email })
            .ToListAsync(cancellationToken);

        foreach (var row in staffEmails)
        {
            result.TryAdd(row.UserId, row.Email!);
        }

        return result;
    }

    /// <summary>
    /// Notifies the guardians of one student, honouring their per-kind preferences.
    /// Used by absence, grade publication, invoice and payment events (Q5).
    /// </summary>
    public static async Task NotifyStudentGuardiansAsync(
        IAppDbContext db,
        Guid studentId,
        NotificationKind kind,
        string titleEn,
        string titleAr,
        string bodyEn,
        string bodyAr,
        string? linkPath,
        CancellationToken cancellationToken)
    {
        var guardianIds = await db.StudentGuardians.AsNoTracking()
            .Where(link => link.StudentId == studentId)
            .Select(link => link.GuardianId)
            .ToListAsync(cancellationToken);

        if (guardianIds.Count == 0)
        {
            return;
        }

        var guardians = await db.Guardians.AsNoTracking()
            .Where(guardian => guardianIds.Contains(guardian.Id) && guardian.UserId != null)
            .ToListAsync(cancellationToken);

        if (guardians.Count == 0)
        {
            return;
        }

        var userIds = guardians.Select(guardian => guardian.UserId!.Value).ToList();
        var preferences = await db.NotificationPreferences.AsNoTracking()
            .Where(preference => userIds.Contains(preference.UserId))
            .ToDictionaryAsync(preference => preference.UserId, cancellationToken);

        var now = DateTimeOffset.UtcNow;
        foreach (var userId in userIds)
        {
            preferences.TryGetValue(userId, out var preference);
            var enabled = KindEnabled(preference, kind);
            if (!enabled)
            {
                continue;
            }

            db.Notifications.Add(new Notification
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                Kind = kind,
                TitleEn = titleEn,
                TitleAr = titleAr,
                BodyEn = bodyEn,
                BodyAr = bodyAr,
                LinkPath = linkPath,
                CreatedAt = now
            });
        }

        var emailUserIds = userIds
            .Where(userId => !preferences.TryGetValue(userId, out var preference) || preference.EmailEnabled)
            .ToList();

        var addresses = new Dictionary<Guid, string>();
        foreach (var guardian in guardians.Where(candidate => emailUserIds.Contains(candidate.UserId!.Value)))
        {
            if (!string.IsNullOrWhiteSpace(guardian.Email))
            {
                addresses[guardian.UserId!.Value] = guardian.Email!;
            }
        }

        var locales = preferences.ToDictionary(
            pair => pair.Key,
            pair => pair.Value.PreferredLocale);

        EnqueueEmails(db, addresses, kind, titleEn, titleAr, bodyEn, bodyAr, linkPath, locales);
    }

    private static bool KindEnabled(NotificationPreference? preference, NotificationKind kind) =>
        preference is null // defaults: everything on
            || preference.InAppEnabled && kind switch
            {
                NotificationKind.Absence => preference.AbsenceAlerts,
                NotificationKind.GradePublished => preference.GradeAlerts,
                NotificationKind.InvoiceIssued or NotificationKind.PaymentReceived => preference.FinanceAlerts,
                NotificationKind.Announcement => preference.AnnouncementAlerts,
                _ => true
            };

    public static async Task<List<NotificationPreference>> LoadOrCreateAsync(
        IAppDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var preference = await db.NotificationPreferences
            .SingleOrDefaultAsync(candidate => candidate.UserId == userId, cancellationToken);

        if (preference is not null)
        {
            return [preference];
        }

        preference = new NotificationPreference { Id = Guid.NewGuid(), UserId = userId };
        db.NotificationPreferences.Add(preference);
        return [preference];
    }

    /// <summary>
    /// Active staff members with a linked user account — the recipients of staff notices.
    /// </summary>
    public static async Task<List<Guid>> ActiveStaffUserIdsAsync(
        IAppDbContext db,
        CancellationToken cancellationToken) =>
        await db.StaffMembers.AsNoTracking()
            .Where(member => member.UserId != null && member.Status == StaffStatus.Active)
            .Select(member => member.UserId!.Value)
            .ToListAsync(cancellationToken);

    /// <summary>Guardian user ids linked to any student in the given sections.</summary>
    public static async Task<List<Guid>> GuardianUserIdsForSectionsAsync(
        IAppDbContext db,
        IReadOnlyCollection<Guid> sectionIds,
        CancellationToken cancellationToken)
    {
        if (sectionIds.Count == 0)
        {
            return [];
        }

        var studentIds = await db.Enrollments.AsNoTracking()
            .Where(enrollment => sectionIds.Contains(enrollment.ClassSectionId)
                && enrollment.Status == EnrollmentStatus.Enrolled)
            .Select(enrollment => enrollment.StudentId)
            .Distinct()
            .ToListAsync(cancellationToken);

        if (studentIds.Count == 0)
        {
            return [];
        }

        var guardianIds = await db.StudentGuardians.AsNoTracking()
            .Where(link => studentIds.Contains(link.StudentId))
            .Select(link => link.GuardianId)
            .Distinct()
            .ToListAsync(cancellationToken);

        return await db.Guardians.AsNoTracking()
            .Where(guardian => guardianIds.Contains(guardian.Id) && guardian.UserId != null)
            .Select(guardian => guardian.UserId!.Value)
            .ToListAsync(cancellationToken);
    }
}
