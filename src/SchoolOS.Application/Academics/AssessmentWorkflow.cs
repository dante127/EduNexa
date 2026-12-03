using MediatR;
using Microsoft.EntityFrameworkCore;
using SchoolOS.Application.Common;
using SchoolOS.Domain.Academics;

namespace SchoolOS.Application.Academics;

public sealed record SubmitAssessmentCommand(Guid Id) : IRequest<AssessmentDto>;

public sealed class SubmitAssessmentHandler(IAppDbContext db, IAcademicsActor actor)
    : IRequestHandler<SubmitAssessmentCommand, AssessmentDto>
{
    public async Task<AssessmentDto> Handle(SubmitAssessmentCommand request, CancellationToken cancellationToken)
    {
        var assessment = await db.Assessments.SingleOrDefaultAsync(a => a.Id == request.Id, cancellationToken)
            ?? throw new NotFoundException("Assessment", request.Id);

        await AssessmentRules.EnsureStaffCanManageAssessmentAsync(
            db, actor, assessment.StaffMemberId, assessment.ClassSectionId, assessment.SubjectId, cancellationToken);

        if (assessment.Status is not (AssessmentStatus.Draft or AssessmentStatus.Open or AssessmentStatus.Closed))
            throw new ConflictException("invalid_assessment_transition", "Only draft/open/closed assessments can be submitted for approval.");

        var components = await db.AssessmentComponents.Where(c => c.AssessmentId == assessment.Id).ToListAsync(cancellationToken);
        if (components.Count == 0)
            throw new ConflictException("assessment_component_required", "An assessment must have at least one component.");
        var componentSum = components.Sum(c => c.WeightPercent);
        if (Math.Abs(componentSum - 100m) > 0.01m)
            throw new ConflictException("invalid_component_weight_sum", $"Component weights must sum to 100. Current sum: {componentSum:0.##}.");

        var componentIds = components.Select(c => c.Id).ToList();
        var grades = await db.Grades.Where(g => componentIds.Contains(g.ComponentId)).ToListAsync(cancellationToken);
        if (grades.Count == 0)
            throw new ConflictException("grades_required", "Enter grades before submitting the assessment for approval.");

        var now = DateTimeOffset.UtcNow;
        foreach (var grade in grades.Where(g => g.Status == GradeStatus.Draft))
        {
            grade.Status = GradeStatus.Submitted;
            grade.SubmittedAt ??= now;
        }

        assessment.Status = AssessmentStatus.Closed;
        await db.SaveChangesAsync(cancellationToken);

        var dtoComponents = components.OrderBy(c => c.Sequence).Select(c => c.ToDto()).ToList();
        return assessment.ToDto(dtoComponents);
    }
}

public sealed record ApproveAssessmentCommand(Guid Id) : IRequest<AssessmentDto>;

public sealed class ApproveAssessmentHandler(IAppDbContext db, IAcademicsActor actor)
    : IRequestHandler<ApproveAssessmentCommand, AssessmentDto>
{
    public async Task<AssessmentDto> Handle(ApproveAssessmentCommand request, CancellationToken cancellationToken)
    {
        if (!actor.CanApprove)
            throw new ConflictException("approval_not_allowed", "Only principals or administrators can approve assessments.");

        var assessment = await db.Assessments.SingleOrDefaultAsync(a => a.Id == request.Id, cancellationToken)
            ?? throw new NotFoundException("Assessment", request.Id);

        if (assessment.Status != AssessmentStatus.Closed)
            throw new ConflictException("invalid_assessment_transition", "Only submitted/closed assessments can be approved.");

        // Q1: assessment weights per (section, subject, term) must sum to exactly 100 before approval.
        var total = await db.Assessments.AsNoTracking()
            .Where(a => a.ClassSectionId == assessment.ClassSectionId
                && a.SubjectId == assessment.SubjectId
                && a.AcademicTermId == assessment.AcademicTermId)
            .SumAsync(a => a.WeightPercent, cancellationToken);
        if (Math.Abs(total - 100m) > 0.01m)
            throw new ConflictException("invalid_assessment_weight_sum", $"Assessment weights for this section/subject/term must sum to 100 before approval. Current sum: {total:0.##}.");

        var components = await db.AssessmentComponents.Where(c => c.AssessmentId == assessment.Id).ToListAsync(cancellationToken);
        var componentIds = components.Select(c => c.Id).ToList();
        var grades = await db.Grades.Where(g => componentIds.Contains(g.ComponentId)).ToListAsync(cancellationToken);
        if (grades.Any(g => g.Status == GradeStatus.Draft))
            throw new ConflictException("grades_not_submitted", "All grades must be submitted before approval.");

        var now = DateTimeOffset.UtcNow;
        foreach (var grade in grades.Where(g => g.Status == GradeStatus.Submitted))
        {
            grade.Status = GradeStatus.Approved;
            grade.ApprovedByUserId = actor.UserId;
            grade.ApprovedAt = now;
        }

        assessment.Status = AssessmentStatus.Approved;
        await db.SaveChangesAsync(cancellationToken);

        return assessment.ToDto(components.OrderBy(c => c.Sequence).Select(c => c.ToDto()).ToList());
    }
}

public sealed record PublishAssessmentCommand(Guid Id) : IRequest<AssessmentDto>;

public sealed class PublishAssessmentHandler(IAppDbContext db, IAcademicsActor actor)
    : IRequestHandler<PublishAssessmentCommand, AssessmentDto>
{
    public async Task<AssessmentDto> Handle(PublishAssessmentCommand request, CancellationToken cancellationToken)
    {
        if (!actor.CanPublish)
            throw new ConflictException("publish_not_allowed", "Only principals or administrators can publish assessments.");

        var assessment = await db.Assessments.SingleOrDefaultAsync(a => a.Id == request.Id, cancellationToken)
            ?? throw new NotFoundException("Assessment", request.Id);

        if (assessment.Status != AssessmentStatus.Approved)
            throw new ConflictException("invalid_assessment_transition", "Only approved assessments can be published.");

        return await db.ExecuteInTransactionAsync(async ct =>
        {
            var components = await db.AssessmentComponents.Where(c => c.AssessmentId == assessment.Id).ToListAsync(ct);
            var componentIds = components.Select(c => c.Id).ToList();
            var grades = await db.Grades.Where(g => componentIds.Contains(g.ComponentId)).ToListAsync(ct);

            var now = DateTimeOffset.UtcNow;
            foreach (var grade in grades.Where(g => g.Status == GradeStatus.Approved))
            {
                grade.Status = GradeStatus.Published;
                grade.PublishedAt = now;
            }

            assessment.Status = AssessmentStatus.Published;
            await db.SaveChangesAsync(ct);

            var publishedCards = await AcademicsPublishing.MaterializeTermResultsAsync(
                db, assessment.AcademicTermId, assessment.ClassSectionId, actor.UserId ?? Guid.Empty, now, ct);

            // Notify families only when a new report card version is actually published — a
            // recomputation that produces no new card must not send duplicate grade alerts.
            foreach (var card in publishedCards)
            {
                await Communication.NotificationDispatch.NotifyStudentGuardiansAsync(
                    db,
                    card.StudentId,
                    Domain.Communication.NotificationKind.GradePublished,
                    "Grades published",
                    "تم نشر العلامات",
                    $"A report card is now available (average {card.OverallAverage:0.##}).",
                    $"كشف العلامات متاح الآن (المعدل {card.OverallAverage:0.##}).",
                    "/portal/grades",
                    ct);
            }

            await db.SaveChangesAsync(ct);
            return assessment.ToDto(components.OrderBy(c => c.Sequence).Select(c => c.ToDto()).ToList());
        }, cancellationToken);
    }
}
