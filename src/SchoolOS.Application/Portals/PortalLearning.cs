using MediatR;
using Microsoft.EntityFrameworkCore;
using SchoolOS.Application.Common;
using SchoolOS.Domain.Learning;

namespace SchoolOS.Application.Portals;

public sealed record PortalHomeworkDto(
    Guid Id,
    Guid ClassSectionId,
    Guid SubjectId,
    string SubjectCode,
    string SubjectNameEn,
    string SubjectNameAr,
    string TitleEn,
    string TitleAr,
    string InstructionsEn,
    string InstructionsAr,
    DateOnly AssignedOn,
    DateOnly DueOn,
    string? SubmissionStatus,
    DateTimeOffset? SubmittedAt,
    string? Feedback,
    decimal? Score);

/// <summary>
/// Published homework for the child's current sections, with that child's own submission
/// state. Drafts and other students' submissions never leave the server.
/// </summary>
public sealed record ListPortalHomeworkQuery(Guid StudentId, bool IncludePast = false)
    : IRequest<List<PortalHomeworkDto>>;

public sealed class ListPortalHomeworkHandler(IAppDbContext db, PortalScopeResolver scope)
    : IRequestHandler<ListPortalHomeworkQuery, List<PortalHomeworkDto>>
{
    public async Task<List<PortalHomeworkDto>> Handle(ListPortalHomeworkQuery request, CancellationToken cancellationToken)
    {
        await scope.RequireStudentAsync(request.StudentId, cancellationToken);

        var sectionIds = await db.Enrollments.AsNoTracking()
            .Where(enrollment => enrollment.StudentId == request.StudentId
                && enrollment.Status == Domain.Students.EnrollmentStatus.Enrolled)
            .Select(enrollment => enrollment.ClassSectionId)
            .ToListAsync(cancellationToken);

        if (sectionIds.Count == 0)
        {
            return [];
        }

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var query = db.HomeworkAssignments.AsNoTracking()
            .Where(assignment => sectionIds.Contains(assignment.ClassSectionId) && assignment.IsPublished);

        if (!request.IncludePast)
        {
            query = query.Where(assignment => assignment.DueOn >= today.AddDays(-14));
        }

        var assignments = await query
            .OrderBy(assignment => assignment.DueOn)
            .ToListAsync(cancellationToken);

        if (assignments.Count == 0)
        {
            return [];
        }

        var assignmentIds = assignments.Select(assignment => assignment.Id).ToList();
        var submissions = await db.HomeworkSubmissions.AsNoTracking()
            .Where(submission => submission.StudentId == request.StudentId
                && assignmentIds.Contains(submission.HomeworkAssignmentId))
            .ToDictionaryAsync(submission => submission.HomeworkAssignmentId, cancellationToken);

        var subjectIds = assignments.Select(assignment => assignment.SubjectId).Distinct().ToList();
        var subjects = await db.Subjects.AsNoTracking()
            .Where(subject => subjectIds.Contains(subject.Id))
            .ToDictionaryAsync(subject => subject.Id, cancellationToken);

        return assignments.Select(assignment =>
        {
            subjects.TryGetValue(assignment.SubjectId, out var subject);
            submissions.TryGetValue(assignment.Id, out var submission);

            return new PortalHomeworkDto(
                assignment.Id,
                assignment.ClassSectionId,
                assignment.SubjectId,
                subject?.Code ?? string.Empty,
                subject?.NameEn ?? string.Empty,
                subject?.NameAr ?? string.Empty,
                assignment.TitleEn,
                assignment.TitleAr,
                assignment.InstructionsEn,
                assignment.InstructionsAr,
                assignment.AssignedOn,
                assignment.DueOn,
                submission?.Status.ToString(),
                submission?.SubmittedAt,
                submission?.Feedback,
                submission?.Score);
        }).ToList();
    }
}

/// <summary>Teacher-facing homework list, including drafts and per-student submission counts.</summary>
public sealed record ListHomeworkQuery(Guid? ClassSectionId, Guid? SubjectId) : IRequest<List<HomeworkAssignmentDto>>;

public sealed record HomeworkAssignmentDto(
    Guid Id,
    Guid ClassSectionId,
    Guid SubjectId,
    Guid AcademicTermId,
    string TitleEn,
    string TitleAr,
    string InstructionsEn,
    string InstructionsAr,
    DateOnly AssignedOn,
    DateOnly DueOn,
    bool IsPublished,
    int SubmissionCount,
    int TotalStudents);

public sealed class ListHomeworkHandler(IAppDbContext db)
    : IRequestHandler<ListHomeworkQuery, List<HomeworkAssignmentDto>>
{
    public async Task<List<HomeworkAssignmentDto>> Handle(ListHomeworkQuery request, CancellationToken cancellationToken)
    {
        var query = db.HomeworkAssignments.AsNoTracking();
        if (request.ClassSectionId is Guid sectionId)
        {
            query = query.Where(assignment => assignment.ClassSectionId == sectionId);
        }
        if (request.SubjectId is Guid subjectId)
        {
            query = query.Where(assignment => assignment.SubjectId == subjectId);
        }

        var assignments = await query
            .OrderByDescending(assignment => assignment.DueOn)
            .Take(200)
            .ToListAsync(cancellationToken);

        if (assignments.Count == 0)
        {
            return [];
        }

        var assignmentIds = assignments.Select(assignment => assignment.Id).ToList();
        var submissionCounts = await db.HomeworkSubmissions.AsNoTracking()
            .Where(submission => assignmentIds.Contains(submission.HomeworkAssignmentId)
                && submission.Status != HomeworkSubmissionStatus.Missing)
            .GroupBy(submission => submission.HomeworkAssignmentId)
            .Select(group => new { AssignmentId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(row => row.AssignmentId, row => row.Count, cancellationToken);

        var sectionIds = assignments.Select(assignment => assignment.ClassSectionId).Distinct().ToList();
        var rosterCounts = await db.Enrollments.AsNoTracking()
            .Where(enrollment => sectionIds.Contains(enrollment.ClassSectionId)
                && enrollment.Status == Domain.Students.EnrollmentStatus.Enrolled)
            .GroupBy(enrollment => enrollment.ClassSectionId)
            .Select(group => new { SectionId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(row => row.SectionId, row => row.Count, cancellationToken);

        return assignments.Select(assignment => new HomeworkAssignmentDto(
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
            submissionCounts.GetValueOrDefault(assignment.Id),
            rosterCounts.GetValueOrDefault(assignment.ClassSectionId))).ToList();
    }
}
