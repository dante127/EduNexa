using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using SchoolOS.Application.Common;
using SchoolOS.Application.Portals;
using SchoolOS.Domain.Learning;
using SchoolOS.Domain.Students;

namespace SchoolOS.Application.Learning;

public sealed record CreateHomeworkCommand(
    Guid ClassSectionId,
    Guid SubjectId,
    Guid AcademicTermId,
    string TitleEn,
    string TitleAr,
    string InstructionsEn,
    string InstructionsAr,
    DateOnly AssignedOn,
    DateOnly DueOn,
    bool PublishNow) : IRequest<HomeworkAssignmentDto>;

public sealed class CreateHomeworkValidator : AbstractValidator<CreateHomeworkCommand>
{
    public CreateHomeworkValidator()
    {
        RuleFor(x => x.TitleEn).NotEmpty().MaximumLength(200);
        RuleFor(x => x.TitleAr).NotEmpty().MaximumLength(200);
        RuleFor(x => x.InstructionsEn).NotEmpty().MaximumLength(4000);
        RuleFor(x => x.InstructionsAr).NotEmpty().MaximumLength(4000);
        RuleFor(x => x.DueOn).GreaterThanOrEqualTo(x => x.AssignedOn);
    }
}

public sealed class CreateHomeworkHandler(IAppDbContext db, IPortalActor actor)
    : IRequestHandler<CreateHomeworkCommand, HomeworkAssignmentDto>
{
    public async Task<HomeworkAssignmentDto> Handle(CreateHomeworkCommand request, CancellationToken cancellationToken)
    {
        var section = await db.ClassSections.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == request.ClassSectionId, cancellationToken)
            ?? throw new NotFoundException("ClassSection", request.ClassSectionId);

        var term = await db.AcademicTerms.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == request.AcademicTermId, cancellationToken)
            ?? throw new NotFoundException("AcademicTerm", request.AcademicTermId);

        if (term.AcademicYearId != section.AcademicYearId)
        {
            throw new ConflictException("term_section_mismatch", "The term does not belong to the section academic year.");
        }

        if (!await db.Subjects.AsNoTracking().AnyAsync(subject => subject.Id == request.SubjectId, cancellationToken))
        {
            throw new NotFoundException("Subject", request.SubjectId);
        }

        var assignment = new HomeworkAssignment
        {
            Id = Guid.NewGuid(),
            ClassSectionId = request.ClassSectionId,
            SubjectId = request.SubjectId,
            AcademicTermId = request.AcademicTermId,
            CreatedByUserId = actor.UserId ?? Guid.Empty,
            TitleEn = request.TitleEn.Trim(),
            TitleAr = request.TitleAr.Trim(),
            InstructionsEn = request.InstructionsEn.Trim(),
            InstructionsAr = request.InstructionsAr.Trim(),
            AssignedOn = request.AssignedOn,
            DueOn = request.DueOn,
            IsPublished = request.PublishNow,
            CreatedAt = DateTimeOffset.UtcNow
        };

        db.HomeworkAssignments.Add(assignment);

        if (request.PublishNow)
        {
            await HomeworkNotifier.NotifyPublishedAsync(db, assignment, cancellationToken);
        }

        await db.SaveChangesAsync(cancellationToken);

        var roster = await db.Enrollments.AsNoTracking()
            .CountAsync(enrollment => enrollment.ClassSectionId == assignment.ClassSectionId
                && enrollment.Status == EnrollmentStatus.Enrolled, cancellationToken);

        return new HomeworkAssignmentDto(
            assignment.Id,
            assignment.ClassSectionId,
            assignment.SubjectId,
            assignment.AcademicTermId,
            assignment.TitleEn,
            assignment.TitleAr,
            assignment.InstructionsEn,
            assignment.InstructionsAr,
            assignment.AssignedOn,
            assignment.DueOn,
            assignment.IsPublished,
            0,
            roster);
    }
}

public sealed record PublishHomeworkCommand(Guid Id) : IRequest<bool>;

public sealed class PublishHomeworkHandler(IAppDbContext db)
    : IRequestHandler<PublishHomeworkCommand, bool>
{
    public async Task<bool> Handle(PublishHomeworkCommand request, CancellationToken cancellationToken)
    {
        var assignment = await db.HomeworkAssignments
            .SingleOrDefaultAsync(candidate => candidate.Id == request.Id, cancellationToken)
            ?? throw new NotFoundException("HomeworkAssignment", request.Id);

        if (assignment.IsPublished)
        {
            throw new ConflictException("homework_already_published", "This homework is already published.");
        }

        assignment.IsPublished = true;
        await HomeworkNotifier.NotifyPublishedAsync(db, assignment, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

public sealed record DeleteHomeworkCommand(Guid Id) : IRequest<bool>;

public sealed class DeleteHomeworkHandler(IAppDbContext db)
    : IRequestHandler<DeleteHomeworkCommand, bool>
{
    public async Task<bool> Handle(DeleteHomeworkCommand request, CancellationToken cancellationToken)
    {
        var assignment = await db.HomeworkAssignments
            .SingleOrDefaultAsync(candidate => candidate.Id == request.Id, cancellationToken)
            ?? throw new NotFoundException("HomeworkAssignment", request.Id);

        if (assignment.IsPublished)
        {
            throw new ConflictException(
                "homework_published_immutable",
                "Published homework cannot be deleted; it is part of the student record.");
        }

        db.HomeworkAssignments.Remove(assignment);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

public sealed record HomeworkSubmissionRowDto(
    Guid StudentId,
    string StudentNumber,
    string FirstNameEn,
    string LastNameEn,
    string FirstNameAr,
    string LastNameAr,
    string Status,
    DateTimeOffset? SubmittedAt,
    string? Note,
    string? Feedback,
    decimal? Score);

public sealed record ListHomeworkSubmissionsQuery(Guid HomeworkId) : IRequest<List<HomeworkSubmissionRowDto>>;

public sealed class ListHomeworkSubmissionsHandler(IAppDbContext db)
    : IRequestHandler<ListHomeworkSubmissionsQuery, List<HomeworkSubmissionRowDto>>
{
    public async Task<List<HomeworkSubmissionRowDto>> Handle(ListHomeworkSubmissionsQuery request, CancellationToken cancellationToken)
    {
        var assignment = await db.HomeworkAssignments.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == request.HomeworkId, cancellationToken)
            ?? throw new NotFoundException("HomeworkAssignment", request.HomeworkId);

        var roster = await db.Enrollments.AsNoTracking()
            .Where(enrollment => enrollment.ClassSectionId == assignment.ClassSectionId
                && enrollment.Status == EnrollmentStatus.Enrolled)
            .Join(
                db.Students.AsNoTracking(),
                enrollment => enrollment.StudentId,
                student => student.Id,
                (_, student) => student)
            .OrderBy(student => student.StudentNumber)
            .ToListAsync(cancellationToken);

        var submissions = await db.HomeworkSubmissions.AsNoTracking()
            .Where(submission => submission.HomeworkAssignmentId == assignment.Id)
            .ToDictionaryAsync(submission => submission.StudentId, cancellationToken);

        return roster.Select(student =>
        {
            submissions.TryGetValue(student.Id, out var submission);
            return new HomeworkSubmissionRowDto(
                student.Id,
                student.StudentNumber,
                student.FirstNameEn,
                student.LastNameEn,
                student.FirstNameAr,
                student.LastNameAr,
                (submission?.Status ?? HomeworkSubmissionStatus.Missing).ToString(),
                submission?.SubmittedAt,
                submission?.Note,
                submission?.Feedback,
                submission?.Score);
        }).ToList();
    }
}

public sealed record HomeworkSubmissionEntry(
    Guid StudentId,
    string Status,
    string? Note,
    string? Feedback,
    decimal? Score);

/// <summary>HTTP body shape for the bulk submission endpoint (keeps MediatR commands flat).</summary>
public sealed record RecordHomeworkSubmissionsRequest(List<HomeworkSubmissionEntry> Entries);

public sealed record RecordHomeworkSubmissionsCommand(Guid HomeworkId, List<HomeworkSubmissionEntry> Entries)
    : IRequest<int>;

public sealed class RecordHomeworkSubmissionsValidator : AbstractValidator<RecordHomeworkSubmissionsCommand>
{
    public RecordHomeworkSubmissionsValidator()
    {
        RuleForEach(x => x.Entries).ChildRules(entry =>
        {
            entry.RuleFor(item => item.Status)
                .Must(status => status is "Submitted" or "Late" or "Missing" or "Graded");
            entry.RuleFor(item => item.Score).GreaterThanOrEqualTo(0).When(item => item.Score is not null);
            entry.RuleFor(item => item.Note).MaximumLength(2000);
            entry.RuleFor(item => item.Feedback).MaximumLength(2000);
        });
    }
}

public sealed class RecordHomeworkSubmissionsHandler(IAppDbContext db, IPortalActor actor)
    : IRequestHandler<RecordHomeworkSubmissionsCommand, int>
{
    public async Task<int> Handle(RecordHomeworkSubmissionsCommand request, CancellationToken cancellationToken)
    {
        var assignment = await db.HomeworkAssignments.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == request.HomeworkId, cancellationToken)
            ?? throw new NotFoundException("HomeworkAssignment", request.HomeworkId);

        var rosterIds = await db.Enrollments.AsNoTracking()
            .Where(enrollment => enrollment.ClassSectionId == assignment.ClassSectionId
                && enrollment.Status == EnrollmentStatus.Enrolled)
            .Select(enrollment => enrollment.StudentId)
            .ToListAsync(cancellationToken);

        if (request.Entries.Any(entry => !rosterIds.Contains(entry.StudentId)))
        {
            throw new ConflictException("student_not_enrolled", "One or more students are not enrolled in this section.");
        }

        var existing = await db.HomeworkSubmissions
            .Where(submission => submission.HomeworkAssignmentId == assignment.Id)
            .ToDictionaryAsync(submission => submission.StudentId, cancellationToken);

        var now = DateTimeOffset.UtcNow;
        foreach (var entry in request.Entries)
        {
            if (!existing.TryGetValue(entry.StudentId, out var submission))
            {
                submission = new HomeworkSubmission
                {
                    Id = Guid.NewGuid(),
                    HomeworkAssignmentId = assignment.Id,
                    StudentId = entry.StudentId
                };
                db.HomeworkSubmissions.Add(submission);
            }

            submission.Status = Enum.Parse<HomeworkSubmissionStatus>(entry.Status);
            submission.Note = entry.Note;
            submission.Feedback = entry.Feedback;
            submission.Score = entry.Score;
            submission.RecordedByUserId = actor.UserId;
            submission.RecordedAt = now;
            submission.SubmittedAt = submission.Status is HomeworkSubmissionStatus.Submitted
                or HomeworkSubmissionStatus.Late
                or HomeworkSubmissionStatus.Graded
                ? now
                : null;
        }

        await db.SaveChangesAsync(cancellationToken);
        return request.Entries.Count;
    }
}

internal static class HomeworkNotifier
{
    /// <summary>
    /// In-app notice to the guardians of every enrolled student in the section. Email is left to
    /// the announcement outbox path; homework volume would otherwise flood parent inboxes.
    /// </summary>
    public static async Task NotifyPublishedAsync(
        IAppDbContext db,
        HomeworkAssignment assignment,
        CancellationToken cancellationToken)
    {
        var guardianUserIds = await Communication.NotificationDispatch.GuardianUserIdsForSectionsAsync(
            db,
            [assignment.ClassSectionId],
            cancellationToken);

        if (guardianUserIds.Count == 0)
        {
            return;
        }

        var preferences = await db.NotificationPreferences.AsNoTracking()
            .Where(preference => guardianUserIds.Contains(preference.UserId))
            .ToDictionaryAsync(preference => preference.UserId, cancellationToken);

        var now = DateTimeOffset.UtcNow;
        foreach (var userId in guardianUserIds)
        {
            if (preferences.TryGetValue(userId, out var preference)
                && (!preference.InAppEnabled || !preference.AnnouncementAlerts))
            {
                continue;
            }

            db.Notifications.Add(new Domain.Communication.Notification
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                Kind = Domain.Communication.NotificationKind.Announcement,
                TitleEn = "New homework assigned",
                TitleAr = "تم تكليف واجب جديد",
                BodyEn = $"{assignment.TitleEn} is due on {assignment.DueOn:yyyy-MM-dd}.",
                BodyAr = $"{assignment.TitleAr} مستحق في {assignment.DueOn:yyyy-MM-dd}.",
                LinkPath = "/portal/homework",
                CreatedAt = now
            });
        }
    }
}
