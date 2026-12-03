using MediatR;
using Microsoft.EntityFrameworkCore;
using SchoolOS.Application.Common;
using SchoolOS.Domain.Students;

namespace SchoolOS.Application.Portals;

/// <summary>
/// Identity of the caller in the portal. Unlike the admin modules, portals never grant a
/// blanket permission: every request is re-checked against the parent-child or
/// student-self relationship (docs/requirements.md §4.9).
/// </summary>
public interface IPortalActor
{
    Guid? UserId { get; }

    bool IsParent { get; }

    bool IsStudent { get; }
}

/// <summary>
/// Resolves and enforces portal scope. Every portal query goes through this resolver so a
/// missing relationship surfaces as 404 (not 403) and never leaks existence
/// (docs/security-plan.md §3 — object-level authorization).
/// </summary>
public sealed class PortalScopeResolver(IAppDbContext db, IPortalActor actor)
{
    public Guid UserId => actor.UserId
        ?? throw new NotFoundException("PortalUser", "anonymous");

    public bool IsParent => actor.IsParent;

    public bool IsStudent => actor.IsStudent;

    /// <summary>Child ids visible to a parent; empty for a student or an unlinked account.</summary>
    public async Task<IReadOnlyList<Guid>> ChildrenIdsAsync(CancellationToken cancellationToken = default)
    {
        if (!actor.IsParent || actor.UserId is not Guid userId)
        {
            return [];
        }

        return await db.Guardians.AsNoTracking()
            .Where(guardian => guardian.UserId == userId)
            .Join(
                db.StudentGuardians.AsNoTracking(),
                guardian => guardian.Id,
                link => link.GuardianId,
                (_, link) => link.StudentId)
            .Distinct()
            .ToListAsync(cancellationToken);
    }

    /// <summary>Student id owned by a student account, or null when the account is unlinked.</summary>
    public async Task<Guid?> SelfStudentIdAsync(CancellationToken cancellationToken = default) =>
        actor.UserId is Guid userId
            ? await db.Students.AsNoTracking()
                .Where(student => student.UserId == userId)
                .Select(student => (Guid?)student.Id)
                .SingleOrDefaultAsync(cancellationToken)
            : null;

    /// <summary>All student ids this caller may read.</summary>
    public async Task<IReadOnlyList<Guid>> AccessibleStudentIdsAsync(CancellationToken cancellationToken = default)
    {
        if (actor.IsParent)
        {
            return await ChildrenIdsAsync(cancellationToken);
        }

        if (actor.IsStudent && await SelfStudentIdAsync(cancellationToken) is Guid self)
        {
            return [self];
        }

        return [];
    }

    /// <summary>
    /// Returns the student id when the caller may read it; throws <see cref="NotFoundException"/>
    /// otherwise so a parent cannot probe for other children's ids.
    /// </summary>
    public async Task<Guid> RequireStudentAsync(Guid studentId, CancellationToken cancellationToken = default)
    {
        var accessible = await AccessibleStudentIdsAsync(cancellationToken);
        if (!accessible.Contains(studentId))
        {
            throw new NotFoundException("Student", studentId);
        }

        return studentId;
    }

    /// <summary>Guards a section-scoped resource (timetable, homework) against the child's enrolment.</summary>
    public async Task<IReadOnlyList<Guid>> AccessibleSectionIdsAsync(CancellationToken cancellationToken = default)
    {
        var studentIds = await AccessibleStudentIdsAsync(cancellationToken);
        if (studentIds.Count == 0)
        {
            return [];
        }

        return await db.Enrollments.AsNoTracking()
            .Where(enrollment => studentIds.Contains(enrollment.StudentId)
                && enrollment.Status == EnrollmentStatus.Enrolled)
            .Select(enrollment => enrollment.ClassSectionId)
            .Distinct()
            .ToListAsync(cancellationToken);
    }
}

public sealed record PortalChildDto(
    Guid StudentId,
    string StudentNumber,
    string FirstNameEn,
    string LastNameEn,
    string FirstNameAr,
    string LastNameAr,
    string? PhotoPath,
    Guid? AcademicYearId,
    Guid? GradeLevelId,
    Guid? ClassSectionId,
    string? GradeNameEn,
    string? GradeNameAr,
    string? SectionName);

/// <summary>Children (or the single self record) available to the portal home screen.</summary>
public sealed record ListPortalChildrenQuery : IRequest<List<PortalChildDto>>;

public sealed class ListPortalChildrenHandler(IAppDbContext db, PortalScopeResolver scope)
    : IRequestHandler<ListPortalChildrenQuery, List<PortalChildDto>>
{
    public async Task<List<PortalChildDto>> Handle(ListPortalChildrenQuery request, CancellationToken cancellationToken)
    {
        var studentIds = await scope.AccessibleStudentIdsAsync(cancellationToken);
        if (studentIds.Count == 0)
        {
            return [];
        }

        var students = await db.Students.AsNoTracking()
            .Where(student => studentIds.Contains(student.Id))
            .OrderBy(student => student.StudentNumber)
            .ToListAsync(cancellationToken);

        var enrollments = await db.Enrollments.AsNoTracking()
            .Where(enrollment => studentIds.Contains(enrollment.StudentId)
                && enrollment.Status == EnrollmentStatus.Enrolled)
            .ToListAsync(cancellationToken);

        var gradeIds = enrollments.Select(enrollment => enrollment.GradeLevelId).Distinct().ToList();
        var grades = await db.GradeLevels.AsNoTracking()
            .Where(level => gradeIds.Contains(level.Id))
            .ToDictionaryAsync(level => level.Id, cancellationToken);

        var sectionIds = enrollments.Select(enrollment => enrollment.ClassSectionId).Distinct().ToList();
        var sections = await db.ClassSections.AsNoTracking()
            .Where(section => sectionIds.Contains(section.Id))
            .ToDictionaryAsync(section => section.Id, cancellationToken);

        return students.Select(student =>
        {
            var enrollment = enrollments
                .Where(candidate => candidate.StudentId == student.Id)
                .OrderByDescending(candidate => candidate.StartDate)
                .FirstOrDefault();

            grades.TryGetValue(enrollment?.GradeLevelId ?? Guid.Empty, out var grade);
            sections.TryGetValue(enrollment?.ClassSectionId ?? Guid.Empty, out var section);

            return new PortalChildDto(
                student.Id,
                student.StudentNumber,
                student.FirstNameEn,
                student.LastNameEn,
                student.FirstNameAr,
                student.LastNameAr,
                student.PhotoPath,
                enrollment?.AcademicYearId,
                enrollment?.GradeLevelId,
                enrollment?.ClassSectionId,
                grade?.NameEn,
                grade?.NameAr,
                section?.Name);
        }).ToList();
    }
}
