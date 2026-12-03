using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using SchoolOS.Application.Common;
using SchoolOS.Application.Portals;
using SchoolOS.Domain.Communication;

namespace SchoolOS.Application.Communication;

public sealed record AnnouncementDto(
    Guid Id,
    string TitleEn,
    string TitleAr,
    string BodyEn,
    string BodyAr,
    string Audience,
    Guid? GradeLevelId,
    Guid? ClassSectionId,
    DateTimeOffset? PublishAt,
    DateTimeOffset? ExpiresAt,
    bool IsPublished,
    DateTimeOffset CreatedAt);

public sealed record ListAnnouncementsQuery(bool IncludeDrafts = false) : IRequest<List<AnnouncementDto>>;

public sealed class ListAnnouncementsHandler(IAppDbContext db)
    : IRequestHandler<ListAnnouncementsQuery, List<AnnouncementDto>>
{
    public async Task<List<AnnouncementDto>> Handle(ListAnnouncementsQuery request, CancellationToken cancellationToken)
    {
        var query = db.Announcements.AsNoTracking();
        if (!request.IncludeDrafts)
        {
            var now = DateTimeOffset.UtcNow;
            query = query.Where(announcement => announcement.IsPublished
                && (announcement.PublishAt == null || announcement.PublishAt <= now)
                && (announcement.ExpiresAt == null || announcement.ExpiresAt > now));
        }

        var announcements = await query
            .OrderByDescending(announcement => announcement.CreatedAt)
            .Take(200)
            .ToListAsync(cancellationToken);

        return announcements.Select(announcement => new AnnouncementDto(
            announcement.Id,
            announcement.TitleEn,
            announcement.TitleAr,
            announcement.BodyEn,
            announcement.BodyAr,
            announcement.Audience.ToString(),
            announcement.GradeLevelId,
            announcement.ClassSectionId,
            announcement.PublishAt,
            announcement.ExpiresAt,
            announcement.IsPublished,
            announcement.CreatedAt)).ToList();
    }
}

public sealed record CreateAnnouncementCommand(
    string TitleEn,
    string TitleAr,
    string BodyEn,
    string BodyAr,
    string Audience,
    Guid? GradeLevelId,
    Guid? ClassSectionId,
    DateTimeOffset? PublishAt,
    DateTimeOffset? ExpiresAt,
    bool PublishNow) : IRequest<AnnouncementDto>;

public sealed class CreateAnnouncementValidator : AbstractValidator<CreateAnnouncementCommand>
{
    public CreateAnnouncementValidator()
    {
        RuleFor(x => x.TitleEn).NotEmpty().MaximumLength(200);
        RuleFor(x => x.TitleAr).NotEmpty().MaximumLength(200);
        RuleFor(x => x.BodyEn).NotEmpty().MaximumLength(4000);
        RuleFor(x => x.BodyAr).NotEmpty().MaximumLength(4000);
        RuleFor(x => x.Audience).Must(audience => audience is "All" or "Staff" or "Parents" or "Students")
            .WithMessage("Audience must be All, Staff, Parents, or Students.");
        RuleFor(x => x.ExpiresAt)
            .GreaterThan(x => x.PublishAt)
            .When(x => x.ExpiresAt is not null && x.PublishAt is not null);
        // A section filter without a grade filter would silently widen scope.
        RuleFor(x => x.ClassSectionId)
            .Null()
            .When(x => x.GradeLevelId is null)
            .WithMessage("A section filter requires a grade level filter.");
    }
}

public sealed class CreateAnnouncementHandler(IAppDbContext db, IPortalActor actor)
    : IRequestHandler<CreateAnnouncementCommand, AnnouncementDto>
{
    public async Task<AnnouncementDto> Handle(CreateAnnouncementCommand request, CancellationToken cancellationToken)
    {
        if (!Enum.TryParse<AnnouncementAudience>(request.Audience, out var audience))
        {
            throw new ConflictException("invalid_audience", "Audience must be All, Staff, Parents, or Students.");
        }

        if (request.ClassSectionId is Guid sectionId)
        {
            var section = await db.ClassSections.AsNoTracking()
                .SingleOrDefaultAsync(candidate => candidate.Id == sectionId, cancellationToken)
                ?? throw new NotFoundException("ClassSection", sectionId);

            if (request.GradeLevelId is Guid gradeId && section.GradeLevelId != gradeId)
            {
                throw new ConflictException("section_grade_mismatch", "The section does not belong to the selected grade.");
            }
        }

        var announcement = new Announcement
        {
            Id = Guid.NewGuid(),
            TitleEn = request.TitleEn.Trim(),
            TitleAr = request.TitleAr.Trim(),
            BodyEn = request.BodyEn.Trim(),
            BodyAr = request.BodyAr.Trim(),
            Audience = audience,
            GradeLevelId = request.GradeLevelId,
            ClassSectionId = request.ClassSectionId,
            PublishAt = request.PublishNow ? null : request.PublishAt,
            ExpiresAt = request.ExpiresAt,
            CreatedByUserId = actor.UserId ?? Guid.Empty,
            CreatedAt = DateTimeOffset.UtcNow,
            IsPublished = request.PublishNow
        };

        db.Announcements.Add(announcement);

        if (request.PublishNow)
        {
            await AnnouncementFanout.EnqueueForUsersAsync(db, announcement, cancellationToken);
        }

        await db.SaveChangesAsync(cancellationToken);

        return new AnnouncementDto(
            announcement.Id,
            announcement.TitleEn,
            announcement.TitleAr,
            announcement.BodyEn,
            announcement.BodyAr,
            announcement.Audience.ToString(),
            announcement.GradeLevelId,
            announcement.ClassSectionId,
            announcement.PublishAt,
            announcement.ExpiresAt,
            announcement.IsPublished,
            announcement.CreatedAt);
    }
}

public sealed record PublishAnnouncementCommand(Guid Id) : IRequest<AnnouncementDto>;

public sealed class PublishAnnouncementHandler(IAppDbContext db)
    : IRequestHandler<PublishAnnouncementCommand, AnnouncementDto>
{
    public async Task<AnnouncementDto> Handle(PublishAnnouncementCommand request, CancellationToken cancellationToken)
    {
        var announcement = await db.Announcements
            .SingleOrDefaultAsync(candidate => candidate.Id == request.Id, cancellationToken)
            ?? throw new NotFoundException("Announcement", request.Id);

        if (announcement.IsPublished)
        {
            throw new ConflictException("announcement_already_published", "This announcement is already published.");
        }

        announcement.IsPublished = true;
        announcement.PublishAt ??= DateTimeOffset.UtcNow;

        await AnnouncementFanout.EnqueueForUsersAsync(db, announcement, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);

        return new AnnouncementDto(
            announcement.Id,
            announcement.TitleEn,
            announcement.TitleAr,
            announcement.BodyEn,
            announcement.BodyAr,
            announcement.Audience.ToString(),
            announcement.GradeLevelId,
            announcement.ClassSectionId,
            announcement.PublishAt,
            announcement.ExpiresAt,
            announcement.IsPublished,
            announcement.CreatedAt);
    }
}

/// <summary>
/// Announcements visible to the signed-in parent or student. Targeting is evaluated against the
/// caller's own children/sections: a section-scoped notice never reaches a family outside that
/// section, and a notice addressed to the other audience is not shown at all.
/// </summary>
public sealed record ListPortalAnnouncementsQuery : IRequest<List<AnnouncementDto>>;

public sealed class ListPortalAnnouncementsHandler(IAppDbContext db, Portals.PortalScopeResolver scope)
    : IRequestHandler<ListPortalAnnouncementsQuery, List<AnnouncementDto>>
{
    public async Task<List<AnnouncementDto>> Handle(ListPortalAnnouncementsQuery request, CancellationToken cancellationToken)
    {
        var studentIds = await scope.AccessibleStudentIdsAsync(cancellationToken);
        if (studentIds.Count == 0)
        {
            return [];
        }

        var audiences = new List<AnnouncementAudience>();
        if (scope.IsParent)
        {
            audiences.Add(AnnouncementAudience.Parents);
        }
        if (scope.IsStudent)
        {
            audiences.Add(AnnouncementAudience.Students);
        }
        audiences.Add(AnnouncementAudience.All);

        var enrollments = await db.Enrollments.AsNoTracking()
            .Where(enrollment => studentIds.Contains(enrollment.StudentId)
                && enrollment.Status == Domain.Students.EnrollmentStatus.Enrolled)
            .Select(enrollment => new { enrollment.GradeLevelId, enrollment.ClassSectionId })
            .ToListAsync(cancellationToken);

        var gradeIds = enrollments.Select(enrollment => enrollment.GradeLevelId).Distinct().ToList();
        var sectionIds = enrollments.Select(enrollment => enrollment.ClassSectionId).Distinct().ToList();

        var now = DateTimeOffset.UtcNow;
        var announcements = await db.Announcements.AsNoTracking()
            .Where(announcement => announcement.IsPublished
                && audiences.Contains(announcement.Audience)
                && (announcement.PublishAt == null || announcement.PublishAt <= now)
                && (announcement.ExpiresAt == null || announcement.ExpiresAt > now))
            .OrderByDescending(announcement => announcement.CreatedAt)
            .Take(100)
            .ToListAsync(cancellationToken);

        // Grade/section targeting is applied after materialization because it depends on the
        // caller's enrolments, not on the announcement row alone.
        return announcements
            .Where(announcement =>
                announcement.ClassSectionId is Guid section ? sectionIds.Contains(section)
                : announcement.GradeLevelId is Guid grade ? gradeIds.Contains(grade)
                : true)
            .Select(announcement => new AnnouncementDto(
                announcement.Id,
                announcement.TitleEn,
                announcement.TitleAr,
                announcement.BodyEn,
                announcement.BodyAr,
                announcement.Audience.ToString(),
                announcement.GradeLevelId,
                announcement.ClassSectionId,
                announcement.PublishAt,
                announcement.ExpiresAt,
                announcement.IsPublished,
                announcement.CreatedAt))
            .ToList();
    }
}

/// <summary>
/// Creates in-app notifications for the targeted users. Runs inside the caller's transaction so
/// announcement publishing is atomic; email delivery is deferred to the outbox dispatcher.
/// </summary>
internal static class AnnouncementFanout
{
    public static async Task EnqueueForUsersAsync(
        IAppDbContext db,
        Announcement announcement,
        CancellationToken cancellationToken)
    {
        var recipients = await ResolveRecipientsAsync(db, announcement, cancellationToken);
        if (recipients.Count == 0)
        {
            return;
        }

        var preferences = await db.NotificationPreferences.AsNoTracking()
            .Where(preference => recipients.Contains(preference.UserId))
            .ToDictionaryAsync(preference => preference.UserId, cancellationToken);

        var now = DateTimeOffset.UtcNow;
        foreach (var userId in recipients)
        {
            if (preferences.TryGetValue(userId, out var preference) && !preference.AnnouncementAlerts)
            {
                continue;
            }

            db.Notifications.Add(new Notification
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                Kind = NotificationKind.Announcement,
                TitleEn = announcement.TitleEn,
                TitleAr = announcement.TitleAr,
                BodyEn = announcement.BodyEn,
                BodyAr = announcement.BodyAr,
                LinkPath = "/portal/announcements",
                CreatedAt = now
            });
        }

        var emailEnabled = preferences.Where(pair => pair.Value.EmailEnabled).Select(pair => pair.Key).ToHashSet();
        var addresses = await NotificationDispatch.ResolveAddressesAsync(
            db,
            recipients.Where(userId => !preferences.ContainsKey(userId) || emailEnabled.Contains(userId)).ToList(),
            cancellationToken);

        NotificationDispatch.EnqueueEmails(
            db,
            addresses,
            NotificationKind.Announcement,
            announcement.TitleEn,
            announcement.TitleAr,
            announcement.BodyEn,
            announcement.BodyAr,
            "/portal/announcements",
            preferences.ToDictionary(pair => pair.Key, pair => pair.Value.PreferredLocale));
    }

    /// <summary>
    /// Audience → user ids. Parents are resolved through their guardian link to the targeted
    /// grade/section; students through their enrolment (docs/requirements.md §4.10).
    /// </summary>
    private static async Task<List<Guid>> ResolveRecipientsAsync(
        IAppDbContext db,
        Announcement announcement,
        CancellationToken cancellationToken)
    {
        var scopeStudentIds = new List<Guid>();

        if (announcement.ClassSectionId is Guid sectionId)
        {
            scopeStudentIds = await db.Enrollments.AsNoTracking()
                .Where(enrollment => enrollment.Status == Domain.Students.EnrollmentStatus.Enrolled
                    && enrollment.ClassSectionId == sectionId)
                .Select(enrollment => enrollment.StudentId)
                .Distinct()
                .ToListAsync(cancellationToken);
        }
        else if (announcement.GradeLevelId is Guid gradeId)
        {
            scopeStudentIds = await db.Enrollments.AsNoTracking()
                .Where(enrollment => enrollment.Status == Domain.Students.EnrollmentStatus.Enrolled
                    && enrollment.GradeLevelId == gradeId)
                .Select(enrollment => enrollment.StudentId)
                .Distinct()
                .ToListAsync(cancellationToken);
        }

        var userIds = new List<Guid>();

        if (announcement.Audience is AnnouncementAudience.Parents or AnnouncementAudience.All)
        {
            var guardiansQuery = db.StudentGuardians.AsNoTracking().AsQueryable();
            if (scopeStudentIds.Count > 0)
            {
                guardiansQuery = guardiansQuery.Where(link => scopeStudentIds.Contains(link.StudentId));
            }

            var guardianIds = await guardiansQuery.Select(link => link.GuardianId).Distinct().ToListAsync(cancellationToken);
            userIds.AddRange(await db.Guardians.AsNoTracking()
                .Where(guardian => guardianIds.Contains(guardian.Id) && guardian.UserId != null)
                .Select(guardian => guardian.UserId!.Value)
                .ToListAsync(cancellationToken));
        }

        if (announcement.Audience is AnnouncementAudience.Students or AnnouncementAudience.All)
        {
            var studentsQuery = db.Students.AsNoTracking().Where(student => student.UserId != null);
            if (scopeStudentIds.Count > 0)
            {
                studentsQuery = studentsQuery.Where(student => scopeStudentIds.Contains(student.Id));
            }

            userIds.AddRange(await studentsQuery.Select(student => student.UserId!.Value).ToListAsync(cancellationToken));
        }

        if (announcement.Audience == AnnouncementAudience.Staff)
        {
            userIds.AddRange(await db.StaffMembers.AsNoTracking()
                .Where(member => member.UserId != null && member.Status == Domain.Staff.StaffStatus.Active)
                .Select(member => member.UserId!.Value)
                .ToListAsync(cancellationToken));
        }

        return userIds.Distinct().ToList();
    }
}
