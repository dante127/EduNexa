using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using SchoolOS.Application.Common;
using SchoolOS.Domain.Academics;

namespace SchoolOS.Application.Academics;

public sealed record AssessmentComponentDto(
    Guid Id,
    Guid AssessmentId,
    string Title,
    decimal MaxMarks,
    decimal WeightPercent,
    int Sequence);

public sealed record AssessmentDto(
    Guid Id,
    Guid AcademicTermId,
    Guid ClassSectionId,
    Guid SubjectId,
    Guid StaffMemberId,
    string Type,
    string Title,
    decimal MaxMarks,
    decimal WeightPercent,
    DateOnly AssessmentDate,
    string Status,
    List<AssessmentComponentDto> Components);

internal static class AssessmentMapping
{
    public static AssessmentDto ToDto(this Assessment assessment, List<AssessmentComponentDto>? components = null) =>
        new(
            assessment.Id,
            assessment.AcademicTermId,
            assessment.ClassSectionId,
            assessment.SubjectId,
            assessment.StaffMemberId,
            assessment.Type,
            assessment.Title,
            assessment.MaxMarks,
            assessment.WeightPercent,
            assessment.AssessmentDate,
            assessment.Status.ToString(),
            components ?? []);

    public static AssessmentComponentDto ToDto(this AssessmentComponent component) =>
        new(component.Id, component.AssessmentId, component.Title, component.MaxMarks, component.WeightPercent, component.Sequence);
}

public sealed record AssessmentComponentInput(
    string Title,
    decimal MaxMarks,
    decimal WeightPercent,
    int Sequence);

public sealed record ListAssessmentsQuery(
    Guid? ClassSectionId,
    Guid? SubjectId,
    Guid? AcademicTermId) : IRequest<List<AssessmentDto>>;

public sealed class ListAssessmentsHandler(IAppDbContext db)
    : IRequestHandler<ListAssessmentsQuery, List<AssessmentDto>>
{
    public async Task<List<AssessmentDto>> Handle(ListAssessmentsQuery request, CancellationToken cancellationToken)
    {
        var query = db.Assessments.AsNoTracking().AsQueryable();
        if (request.ClassSectionId is Guid sectionId)
            query = query.Where(a => a.ClassSectionId == sectionId);
        if (request.SubjectId is Guid subjectId)
            query = query.Where(a => a.SubjectId == subjectId);
        if (request.AcademicTermId is Guid termId)
            query = query.Where(a => a.AcademicTermId == termId);

        var assessments = await query.OrderBy(a => a.AssessmentDate).ThenBy(a => a.Title).ToListAsync(cancellationToken);
        var ids = assessments.Select(a => a.Id).ToList();
        var components = await db.AssessmentComponents.AsNoTracking()
            .Where(c => ids.Contains(c.AssessmentId))
            .OrderBy(c => c.AssessmentId).ThenBy(c => c.Sequence)
            .ToListAsync(cancellationToken);

        return assessments.Select(a => a.ToDto(
            components.Where(c => c.AssessmentId == a.Id).Select(c => c.ToDto()).ToList())).ToList();
    }
}

public sealed record GetAssessmentQuery(Guid Id) : IRequest<AssessmentDto>;

public sealed class GetAssessmentHandler(IAppDbContext db)
    : IRequestHandler<GetAssessmentQuery, AssessmentDto>
{
    public async Task<AssessmentDto> Handle(GetAssessmentQuery request, CancellationToken cancellationToken)
    {
        var assessment = await db.Assessments.AsNoTracking()
            .SingleOrDefaultAsync(a => a.Id == request.Id, cancellationToken)
            ?? throw new NotFoundException("Assessment", request.Id);
        var components = await db.AssessmentComponents.AsNoTracking()
            .Where(c => c.AssessmentId == assessment.Id)
            .OrderBy(c => c.Sequence)
            .Select(c => c.ToDto())
            .ToListAsync(cancellationToken);
        return assessment.ToDto(components);
    }
}

internal static class AssessmentRules
{
    public static void ValidateComponents(List<AssessmentComponentInput> components)
    {
        if (components.Count == 0)
            throw new ConflictException("assessment_component_required", "An assessment must have at least one component.");

        var sequences = components.Select(c => c.Sequence).ToList();
        if (sequences.Count != sequences.Distinct().Count())
            throw new ConflictException("duplicate_component_sequence", "Component sequences must be unique within the assessment.");

        var sum = components.Sum(c => c.WeightPercent);
        if (Math.Abs(sum - 100m) > 0.01m)
            throw new ConflictException("invalid_component_weight_sum", $"Component weights must sum to 100. Current sum: {sum:0.##}.");

        foreach (var component in components)
        {
            if (component.MaxMarks <= 0)
                throw new ConflictException("invalid_component_max_marks", "Component max marks must be greater than zero.");
            if (component.WeightPercent < 0 || component.WeightPercent > 100)
                throw new ConflictException("invalid_component_weight", "Component weight must be between 0 and 100.");
        }
    }

    public static async Task ValidateSectionWeightsAsync(
        IAppDbContext db,
        Guid assessmentId,
        Guid classSectionId,
        Guid subjectId,
        Guid academicTermId,
        decimal weightPercent,
        CancellationToken cancellationToken)
    {
        var otherSum = await db.Assessments.AsNoTracking()
            .Where(a => a.Id != assessmentId
                && a.ClassSectionId == classSectionId
                && a.SubjectId == subjectId
                && a.AcademicTermId == academicTermId)
            .SumAsync(a => (decimal?)a.WeightPercent, cancellationToken) ?? 0m;

        var total = otherSum + weightPercent;
        if (total > 100.01m)
        {
            throw new ConflictException(
                "invalid_assessment_weight_sum",
                $"Assessment weights for this section/subject/term cannot exceed 100. Current total: {total:0.##}.");
        }
    }

    public static async Task EnsureStaffCanManageAssessmentAsync(
        IAppDbContext db,
        IAcademicsActor actor,
        Guid staffMemberId,
        Guid classSectionId,
        Guid subjectId,
        CancellationToken cancellationToken)
    {
        if (actor.IsPrivileged)
            return;

        if (actor.UserId is not Guid userId)
            throw new ConflictException("assessment_scope_violation", "The actor identity is missing.");

        var staff = await db.StaffMembers.AsNoTracking()
            .SingleOrDefaultAsync(s => s.Id == staffMemberId, cancellationToken)
            ?? throw new NotFoundException("StaffMember", staffMemberId);

        if (staff.UserId != userId)
            throw new ConflictException("assessment_scope_violation", "You can only manage your own assessments.");

        var assigned = await db.TeacherAssignments.AsNoTracking()
            .AnyAsync(a => a.StaffMemberId == staffMemberId
                && a.ClassSectionId == classSectionId
                && a.SubjectId == subjectId, cancellationToken);
        if (!assigned)
            throw new ConflictException("assessment_scope_violation", "The teacher is not assigned to this section/subject.");
    }
}

public sealed record CreateAssessmentCommand(
    Guid AcademicTermId,
    Guid ClassSectionId,
    Guid SubjectId,
    Guid StaffMemberId,
    string Type,
    string Title,
    decimal MaxMarks,
    decimal WeightPercent,
    DateOnly AssessmentDate,
    List<AssessmentComponentInput> Components) : IRequest<AssessmentDto>;

public sealed class CreateAssessmentValidator : AbstractValidator<CreateAssessmentCommand>
{
    public CreateAssessmentValidator()
    {
        RuleFor(x => x.Type).NotEmpty().MaximumLength(50);
        RuleFor(x => x.Title).NotEmpty().MaximumLength(200);
        RuleFor(x => x.MaxMarks).GreaterThan(0);
        RuleFor(x => x.WeightPercent).InclusiveBetween(0, 100);
        RuleFor(x => x.Components).NotEmpty();
        RuleForEach(x => x.Components).ChildRules(component =>
        {
            component.RuleFor(c => c.Title).NotEmpty().MaximumLength(150);
            component.RuleFor(c => c.MaxMarks).GreaterThan(0);
            component.RuleFor(c => c.WeightPercent).InclusiveBetween(0, 100);
            component.RuleFor(c => c.Sequence).GreaterThan(0);
        });
    }
}

public sealed class CreateAssessmentHandler(IAppDbContext db, IAcademicsActor actor)
    : IRequestHandler<CreateAssessmentCommand, AssessmentDto>
{
    public async Task<AssessmentDto> Handle(CreateAssessmentCommand request, CancellationToken cancellationToken)
    {
        AssessmentRules.ValidateComponents(request.Components);

        var term = await db.AcademicTerms.AsNoTracking().SingleOrDefaultAsync(t => t.Id == request.AcademicTermId, cancellationToken)
            ?? throw new NotFoundException("AcademicTerm", request.AcademicTermId);
        var section = await db.ClassSections.AsNoTracking().SingleOrDefaultAsync(s => s.Id == request.ClassSectionId, cancellationToken)
            ?? throw new NotFoundException("ClassSection", request.ClassSectionId);
        _ = await db.Subjects.AsNoTracking().SingleOrDefaultAsync(s => s.Id == request.SubjectId, cancellationToken)
            ?? throw new NotFoundException("Subject", request.SubjectId);
        _ = await db.StaffMembers.AsNoTracking().SingleOrDefaultAsync(s => s.Id == request.StaffMemberId, cancellationToken)
            ?? throw new NotFoundException("StaffMember", request.StaffMemberId);

        if (section.AcademicYearId != term.AcademicYearId)
            throw new ConflictException("term_section_mismatch", "The academic term does not belong to the section academic year.");

        await AssessmentRules.EnsureStaffCanManageAssessmentAsync(
            db, actor, request.StaffMemberId, request.ClassSectionId, request.SubjectId, cancellationToken);

        var assessmentId = Guid.NewGuid();
        await AssessmentRules.ValidateSectionWeightsAsync(
            db, assessmentId, request.ClassSectionId, request.SubjectId, request.AcademicTermId, request.WeightPercent, cancellationToken);

        var assessment = new Assessment
        {
            Id = assessmentId,
            AcademicTermId = request.AcademicTermId,
            ClassSectionId = request.ClassSectionId,
            SubjectId = request.SubjectId,
            StaffMemberId = request.StaffMemberId,
            Type = request.Type.Trim(),
            Title = request.Title.Trim(),
            MaxMarks = request.MaxMarks,
            WeightPercent = request.WeightPercent,
            AssessmentDate = request.AssessmentDate,
            Status = AssessmentStatus.Draft
        };

        var components = request.Components.Select(c => new AssessmentComponent
        {
            Id = Guid.NewGuid(),
            AssessmentId = assessmentId,
            Title = c.Title.Trim(),
            MaxMarks = c.MaxMarks,
            WeightPercent = c.WeightPercent,
            Sequence = c.Sequence
        }).ToList();

        db.Assessments.Add(assessment);
        db.AssessmentComponents.AddRange(components);
        await db.SaveChangesAsync(cancellationToken);
        return assessment.ToDto(components.Select(c => c.ToDto()).ToList());
    }
}

public sealed record UpdateAssessmentCommand(
    Guid Id,
    string Type,
    string Title,
    decimal MaxMarks,
    decimal WeightPercent,
    DateOnly AssessmentDate,
    List<AssessmentComponentInput> Components) : IRequest<AssessmentDto>;

public sealed class UpdateAssessmentValidator : AbstractValidator<UpdateAssessmentCommand>
{
    public UpdateAssessmentValidator()
    {
        RuleFor(x => x.Type).NotEmpty().MaximumLength(50);
        RuleFor(x => x.Title).NotEmpty().MaximumLength(200);
        RuleFor(x => x.MaxMarks).GreaterThan(0);
        RuleFor(x => x.WeightPercent).InclusiveBetween(0, 100);
        RuleFor(x => x.Components).NotEmpty();
    }
}

public sealed class UpdateAssessmentHandler(IAppDbContext db, IAcademicsActor actor)
    : IRequestHandler<UpdateAssessmentCommand, AssessmentDto>
{
    public async Task<AssessmentDto> Handle(UpdateAssessmentCommand request, CancellationToken cancellationToken)
    {
        AssessmentRules.ValidateComponents(request.Components);

        var assessment = await db.Assessments.SingleOrDefaultAsync(a => a.Id == request.Id, cancellationToken)
            ?? throw new NotFoundException("Assessment", request.Id);

        if (assessment.Status is AssessmentStatus.Approved or AssessmentStatus.Published)
            throw new ConflictException("assessment_locked", "Approved or published assessments cannot be edited.");

        await AssessmentRules.EnsureStaffCanManageAssessmentAsync(
            db, actor, assessment.StaffMemberId, assessment.ClassSectionId, assessment.SubjectId, cancellationToken);

        await AssessmentRules.ValidateSectionWeightsAsync(
            db, assessment.Id, assessment.ClassSectionId, assessment.SubjectId, assessment.AcademicTermId, request.WeightPercent, cancellationToken);

        var existingComponents = await db.AssessmentComponents
            .Where(c => c.AssessmentId == assessment.Id)
            .ToListAsync(cancellationToken);

        var gradesExist = await db.Grades.AnyAsync(g => g.AssessmentId == assessment.Id, cancellationToken);
        if (gradesExist)
        {
            var existingIds = existingComponents.Select(c => c.Id).ToHashSet();
            // If grades exist, component identity is preserved by sequence.
            var incomingSequences = request.Components.Select(c => c.Sequence).ToHashSet();
            if (!incomingSequences.SetEquals(existingComponents.Select(c => c.Sequence).ToHashSet()))
                throw new ConflictException("assessment_has_grades", "Component structure cannot change after grades exist.");
        }

        db.AssessmentComponents.RemoveRange(existingComponents);

        var newComponents = request.Components.Select(c => new AssessmentComponent
        {
            Id = Guid.NewGuid(),
            AssessmentId = assessment.Id,
            Title = c.Title.Trim(),
            MaxMarks = c.MaxMarks,
            WeightPercent = c.WeightPercent,
            Sequence = c.Sequence
        }).ToList();

        assessment.Type = request.Type.Trim();
        assessment.Title = request.Title.Trim();
        assessment.MaxMarks = request.MaxMarks;
        assessment.WeightPercent = request.WeightPercent;
        assessment.AssessmentDate = request.AssessmentDate;

        db.AssessmentComponents.AddRange(newComponents);
        await db.SaveChangesAsync(cancellationToken);
        return assessment.ToDto(newComponents.Select(c => c.ToDto()).ToList());
    }
}
