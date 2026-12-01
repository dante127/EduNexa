using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using SchoolOS.Application.Common;
using SchoolOS.Domain.Academics;

namespace SchoolOS.Application.Academics;

public sealed record GradeDto(
    Guid Id,
    Guid StudentId,
    Guid AssessmentId,
    Guid ComponentId,
    decimal Score,
    string Status,
    Guid EnteredByStaffId,
    DateTimeOffset? SubmittedAt,
    Guid? ApprovedByUserId,
    DateTimeOffset? ApprovedAt,
    DateTimeOffset? PublishedAt);

public sealed record GradeChangeDto(
    Guid Id,
    Guid GradeId,
    decimal OldScore,
    decimal NewScore,
    string Reason,
    Guid ChangedByUserId,
    DateTimeOffset ChangedAt);

internal static class GradeMapping
{
    public static GradeDto ToDto(this Grade grade) =>
        new(
            grade.Id,
            grade.StudentId,
            grade.AssessmentId,
            grade.ComponentId,
            grade.Score,
            grade.Status.ToString(),
            grade.EnteredByStaffId,
            grade.SubmittedAt,
            grade.ApprovedByUserId,
            grade.ApprovedAt,
            grade.PublishedAt);

    public static GradeChangeDto ToDto(this GradeChange change) =>
        new(change.Id, change.GradeId, change.OldScore, change.NewScore, change.Reason, change.ChangedByUserId, change.ChangedAt);
}

public sealed record ListAssessmentGradesQuery(Guid AssessmentId) : IRequest<List<GradeDto>>;

public sealed class ListAssessmentGradesHandler(IAppDbContext db)
    : IRequestHandler<ListAssessmentGradesQuery, List<GradeDto>>
{
    public async Task<List<GradeDto>> Handle(ListAssessmentGradesQuery request, CancellationToken cancellationToken) =>
        (await db.Grades.AsNoTracking()
            .Where(g => g.AssessmentId == request.AssessmentId)
            .OrderBy(g => g.StudentId).ThenBy(g => g.ComponentId)
            .ToListAsync(cancellationToken))
        .Select(g => g.ToDto())
        .ToList();
}

public sealed record GradeEntryInput(Guid StudentId, Guid ComponentId, decimal Score);

public sealed record SubmitGradesCommand(Guid AssessmentId, List<GradeEntryInput> Entries) : IRequest<int>;

public sealed class SubmitGradesValidator : AbstractValidator<SubmitGradesCommand>
{
    public SubmitGradesValidator()
    {
        RuleFor(x => x.Entries).NotEmpty();
        RuleForEach(x => x.Entries).ChildRules(entry =>
        {
            entry.RuleFor(e => e.Score).GreaterThanOrEqualTo(0);
        });
    }
}

public sealed class SubmitGradesHandler(IAppDbContext db, IAcademicsActor actor)
    : IRequestHandler<SubmitGradesCommand, int>
{
    public async Task<int> Handle(SubmitGradesCommand request, CancellationToken cancellationToken)
    {
        var assessment = await db.Assessments.SingleOrDefaultAsync(a => a.Id == request.AssessmentId, cancellationToken)
            ?? throw new NotFoundException("Assessment", request.AssessmentId);

        await AssessmentRules.EnsureStaffCanManageAssessmentAsync(
            db, actor, assessment.StaffMemberId, assessment.ClassSectionId, assessment.SubjectId, cancellationToken);

        if (assessment.Status is AssessmentStatus.Approved or AssessmentStatus.Published)
            throw new ConflictException("assessment_locked", "Grades cannot be edited after assessment approval/publication; use the grade correction flow.");

        var components = await db.AssessmentComponents.AsNoTracking()
            .Where(c => c.AssessmentId == assessment.Id)
            .ToListAsync(cancellationToken);
        var componentById = components.ToDictionary(c => c.Id);

        var distinctEntries = request.Entries
            .Select(e => (e.StudentId, e.ComponentId))
            .ToList();
        if (distinctEntries.Count != distinctEntries.Distinct().Count())
            throw new ConflictException("duplicate_grade_entry", "A student/component grade appears more than once.");

        var studentIds = request.Entries.Select(e => e.StudentId).Distinct().ToList();
        var enrolled = await db.Enrollments.AsNoTracking()
            .Where(e => e.ClassSectionId == assessment.ClassSectionId
                && e.Status == Domain.Students.EnrollmentStatus.Enrolled
                && studentIds.Contains(e.StudentId))
            .Select(e => e.StudentId)
            .Distinct()
            .ToListAsync(cancellationToken);
        var enrolledSet = enrolled.ToHashSet();
        if (studentIds.Any(id => !enrolledSet.Contains(id)))
            throw new ConflictException("student_not_enrolled", "One or more students are not enrolled in this section.");

        var entryComponentIds = request.Entries.Select(e => e.ComponentId).Distinct().ToList();
        var existing = await db.Grades
            .Where(g => g.AssessmentId == assessment.Id && entryComponentIds.Contains(g.ComponentId) && studentIds.Contains(g.StudentId))
            .ToListAsync(cancellationToken);

        var now = DateTimeOffset.UtcNow;
        foreach (var entry in request.Entries)
        {
            if (!componentById.TryGetValue(entry.ComponentId, out var component) || component.AssessmentId != assessment.Id)
                throw new ConflictException("invalid_component", "One or more grade entries reference an invalid component.");
            if (entry.Score > component.MaxMarks)
                throw new ConflictException("score_exceeds_max", $"Score {entry.Score} exceeds component max marks {component.MaxMarks}.");

            var grade = existing.SingleOrDefault(g => g.StudentId == entry.StudentId && g.ComponentId == entry.ComponentId);
            if (grade is null)
            {
                db.Grades.Add(new Grade
                {
                    Id = Guid.NewGuid(),
                    StudentId = entry.StudentId,
                    AssessmentId = assessment.Id,
                    ComponentId = entry.ComponentId,
                    Score = entry.Score,
                    Status = GradeStatus.Draft,
                    EnteredByStaffId = assessment.StaffMemberId,
                    SubmittedAt = null
                });
                continue;
            }

            if (grade.Status is GradeStatus.Approved or GradeStatus.Published)
                throw new ConflictException("grade_locked", "Approved/published grades require the correction flow.");

            grade.Score = entry.Score;
            grade.Status = GradeStatus.Draft;
            grade.SubmittedAt = null;
            grade.EnteredByStaffId = assessment.StaffMemberId;
        }

        if (assessment.Status == AssessmentStatus.Closed)
            assessment.Status = AssessmentStatus.Open;

        await db.SaveChangesAsync(cancellationToken);
        return request.Entries.Count;
    }
}

public sealed record CorrectGradeCommand(Guid GradeId, decimal NewScore, string Reason) : IRequest<GradeDto>;

public sealed class CorrectGradeValidator : AbstractValidator<CorrectGradeCommand>
{
    public CorrectGradeValidator()
    {
        RuleFor(x => x.NewScore).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(500);
    }
}

public sealed class CorrectGradeHandler(IAppDbContext db, IAcademicsActor actor)
    : IRequestHandler<CorrectGradeCommand, GradeDto>
{
    public async Task<GradeDto> Handle(CorrectGradeCommand request, CancellationToken cancellationToken)
    {
        if (actor.UserId is not Guid actorUserId)
            throw new ConflictException("actor_required", "An authenticated user is required for grade correction.");

        var grade = await db.Grades.SingleOrDefaultAsync(g => g.Id == request.GradeId, cancellationToken)
            ?? throw new NotFoundException("Grade", request.GradeId);

        var component = await db.AssessmentComponents.AsNoTracking()
            .SingleAsync(c => c.Id == grade.ComponentId, cancellationToken);
        if (request.NewScore > component.MaxMarks)
            throw new ConflictException("score_exceeds_max", $"Score {request.NewScore} exceeds component max marks {component.MaxMarks}.");

        var assessment = await db.Assessments.SingleOrDefaultAsync(a => a.Id == grade.AssessmentId, cancellationToken)
            ?? throw new NotFoundException("Assessment", grade.AssessmentId);

        // Only privileged/principal/admin can correct after approval/publication; teacher can correct draft/submitted.
        var isPrivilegedCorrection = actor.CanApprove;
        if (grade.Status is GradeStatus.Approved or GradeStatus.Published)
        {
            if (!isPrivilegedCorrection)
                throw new ConflictException("correction_not_allowed", "Only principals or administrators can correct approved/published grades.");
        }
        else
        {
            await AssessmentRules.EnsureStaffCanManageAssessmentAsync(
                db, actor, assessment.StaffMemberId, assessment.ClassSectionId, assessment.SubjectId, cancellationToken);
        }

        if (request.NewScore == grade.Score)
            return grade.ToDto();

        var now = DateTimeOffset.UtcNow;
        db.GradeChanges.Add(new GradeChange
        {
            Id = Guid.NewGuid(),
            GradeId = grade.Id,
            OldScore = grade.Score,
            NewScore = request.NewScore,
            Reason = request.Reason.Trim(),
            ChangedByUserId = actorUserId,
            ChangedAt = now
        });

        grade.Score = request.NewScore;

        if (grade.Status is GradeStatus.Approved or GradeStatus.Published)
        {
            // After publication/approval, correction reopens the assessment for re-approval.
            grade.Status = GradeStatus.Submitted;
            grade.SubmittedAt = now;
            grade.ApprovedByUserId = null;
            grade.ApprovedAt = null;
            grade.PublishedAt = null;
            if (assessment.Status is AssessmentStatus.Approved or AssessmentStatus.Published)
                assessment.Status = AssessmentStatus.Closed;
        }

        await db.SaveChangesAsync(cancellationToken);
        return grade.ToDto();
    }
}

public sealed record ListGradeChangesQuery(Guid GradeId) : IRequest<List<GradeChangeDto>>;

public sealed class ListGradeChangesHandler(IAppDbContext db)
    : IRequestHandler<ListGradeChangesQuery, List<GradeChangeDto>>
{
    public async Task<List<GradeChangeDto>> Handle(ListGradeChangesQuery request, CancellationToken cancellationToken) =>
        (await db.GradeChanges.AsNoTracking()
            .Where(c => c.GradeId == request.GradeId)
            .OrderByDescending(c => c.ChangedAt)
            .ToListAsync(cancellationToken))
        .Select(c => c.ToDto())
        .ToList();
}
