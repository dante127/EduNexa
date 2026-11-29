using Microsoft.EntityFrameworkCore;
using SchoolOS.Application.Common;
using SchoolOS.Domain.Students;
using SchoolOS.Domain.Structure;

namespace SchoolOS.Application.Students;

/// <summary>
/// Enrollment invariants shared by the direct enrollment and admission-enrollment paths
/// (docs/database-design.md §4, docs/requirements.md §4.3): the section must belong to the
/// year and grade, the start date must fall inside the academic year, and the section must
/// have a free seat.
/// </summary>
internal static class EnrollmentRules
{
    /// <summary>
    /// Validates the section/date combination and returns the loaded section so callers can
    /// reuse it. Capacity is checked against open enrollments for that section.
    /// </summary>
    public static async Task<ClassSection> EnsureSectionAcceptsEnrollmentAsync(
        IAppDbContext db,
        Guid academicYearId,
        Guid gradeLevelId,
        Guid classSectionId,
        DateOnly startDate,
        CancellationToken cancellationToken)
    {
        var year = await db.AcademicYears.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == academicYearId, cancellationToken)
            ?? throw new NotFoundException("AcademicYear", academicYearId);

        var section = await db.ClassSections.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == classSectionId, cancellationToken)
            ?? throw new NotFoundException("ClassSection", classSectionId);

        if (section.AcademicYearId != academicYearId || section.GradeLevelId != gradeLevelId)
        {
            throw new ConflictException(
                "section_mismatch",
                "The section does not belong to the requested academic year and grade level.");
        }

        if (startDate < year.StartDate || startDate > year.EndDate)
        {
            throw new ConflictException(
                "enrollment_outside_year",
                $"The enrollment start date must fall within the academic year ({year.StartDate:yyyy-MM-dd} .. {year.EndDate:yyyy-MM-dd}).");
        }

        var enrolledCount = await db.Enrollments.CountAsync(
            enrollment => enrollment.ClassSectionId == classSectionId
                && enrollment.AcademicYearId == academicYearId
                && enrollment.Status == EnrollmentStatus.Enrolled,
            cancellationToken);

        if (enrolledCount >= section.Capacity)
        {
            throw new ConflictException(
                "section_full",
                $"The section is at full capacity ({section.Capacity} students).");
        }

        return section;
    }

    /// <summary>Rejects a student that already has an open enrollment for the year.</summary>
    public static async Task EnsureNoOpenEnrollmentAsync(
        IAppDbContext db,
        Guid studentId,
        Guid academicYearId,
        CancellationToken cancellationToken)
    {
        var alreadyOpen = await db.Enrollments.AnyAsync(
            enrollment => enrollment.StudentId == studentId
                && enrollment.AcademicYearId == academicYearId
                && enrollment.Status == EnrollmentStatus.Enrolled,
            cancellationToken);

        if (alreadyOpen)
        {
            throw new ConflictException(
                "already_enrolled",
                "The student already has an open enrollment for this academic year.");
        }
    }
}
