using MediatR;
using Microsoft.EntityFrameworkCore;
using SchoolOS.Application.Common;
using SchoolOS.Domain.Attendance;
using SchoolOS.Domain.Students;

namespace SchoolOS.Application.Portals;

public sealed record PortalAttendanceRowDto(
    DateOnly Date,
    string Status,
    int? MinutesLate,
    string? Reason,
    string? Note);

public sealed record PortalAttendanceDto(
    Guid StudentId,
    DateOnly From,
    DateOnly To,
    int Present,
    int Absent,
    int Late,
    int Excused,
    int Total,
    List<PortalAttendanceRowDto> Rows);

/// <summary>
/// Attendance history for one child. The student id is validated by the scope resolver, so an
/// out-of-scope id is indistinguishable from a missing one (404).
/// </summary>
public sealed record GetPortalAttendanceQuery(Guid StudentId, DateOnly From, DateOnly To)
    : IRequest<PortalAttendanceDto>;

public sealed class GetPortalAttendanceHandler(IAppDbContext db, PortalScopeResolver scope)
    : IRequestHandler<GetPortalAttendanceQuery, PortalAttendanceDto>
{
    public async Task<PortalAttendanceDto> Handle(GetPortalAttendanceQuery request, CancellationToken cancellationToken)
    {
        await scope.RequireStudentAsync(request.StudentId, cancellationToken);

        var records = await db.AttendanceRecords.AsNoTracking()
            .Where(record => record.StudentId == request.StudentId
                && record.AttendanceDate >= request.From
                && record.AttendanceDate <= request.To)
            .OrderByDescending(record => record.AttendanceDate)
            .ToListAsync(cancellationToken);

        var rows = records
            .Select(record => new PortalAttendanceRowDto(
                record.AttendanceDate,
                record.Status.ToString(),
                record.MinutesLate,
                record.Reason,
                record.Note))
            .ToList();

        return new PortalAttendanceDto(
            request.StudentId,
            request.From,
            request.To,
            records.Count(record => record.Status == AttendanceStatus.Present),
            records.Count(record => record.Status == AttendanceStatus.Absent),
            records.Count(record => record.Status == AttendanceStatus.Late),
            records.Count(record => record.Status == AttendanceStatus.Excused),
            records.Count,
            rows);
    }
}

public sealed record PortalGradeDto(
    Guid AcademicTermId,
    string TermName,
    Guid SubjectId,
    string SubjectCode,
    string SubjectNameEn,
    string SubjectNameAr,
    decimal Average,
    string Outcome,
    int Version);

/// <summary>
/// Published term results only. Draft or unapproved computations never reach the portal:
/// the <c>ReportCards</c> row is the publication marker (Q1/Q10).
/// </summary>
public sealed record ListPortalGradesQuery(Guid StudentId) : IRequest<List<PortalGradeDto>>;

public sealed class ListPortalGradesHandler(IAppDbContext db, PortalScopeResolver scope)
    : IRequestHandler<ListPortalGradesQuery, List<PortalGradeDto>>
{
    public async Task<List<PortalGradeDto>> Handle(ListPortalGradesQuery request, CancellationToken cancellationToken)
    {
        await scope.RequireStudentAsync(request.StudentId, cancellationToken);

        var publishedTermIds = await db.ReportCards.AsNoTracking()
            .Where(card => card.StudentId == request.StudentId)
            .Select(card => card.AcademicTermId)
            .Distinct()
            .ToListAsync(cancellationToken);

        if (publishedTermIds.Count == 0)
        {
            return [];
        }

        var results = await db.TermSubjectResults.AsNoTracking()
            .Where(result => result.StudentId == request.StudentId
                && publishedTermIds.Contains(result.AcademicTermId))
            .ToListAsync(cancellationToken);

        // Keep only the newest version per term+subject (corrections bump the version).
        var latest = results
            .GroupBy(result => new { result.AcademicTermId, result.SubjectId })
            .Select(group => group.OrderByDescending(result => result.Version).First())
            .ToList();

        var subjectIds = latest.Select(result => result.SubjectId).Distinct().ToList();
        var subjects = await db.Subjects.AsNoTracking()
            .Where(subject => subjectIds.Contains(subject.Id))
            .ToDictionaryAsync(subject => subject.Id, cancellationToken);

        var termIds = latest.Select(result => result.AcademicTermId).Distinct().ToList();
        var terms = await db.AcademicTerms.AsNoTracking()
            .Where(term => termIds.Contains(term.Id))
            .ToDictionaryAsync(term => term.Id, cancellationToken);

        return latest
            .OrderByDescending(result => terms.TryGetValue(result.AcademicTermId, out var term) ? term.Sequence : 0)
            .ThenBy(result => subjects.TryGetValue(result.SubjectId, out var subject) ? subject.Code : string.Empty)
            .Select(result =>
            {
                subjects.TryGetValue(result.SubjectId, out var subject);
                terms.TryGetValue(result.AcademicTermId, out var term);

                return new PortalGradeDto(
                    result.AcademicTermId,
                    term?.Name ?? string.Empty,
                    result.SubjectId,
                    subject?.Code ?? string.Empty,
                    subject?.NameEn ?? string.Empty,
                    subject?.NameAr ?? string.Empty,
                    result.Average,
                    result.Outcome.ToString(),
                    result.Version);
            })
            .ToList();
    }
}

public sealed record PortalTimetableSlotDto(
    int DayOfWeek,
    string StartTime,
    string EndTime,
    string SubjectCode,
    string SubjectNameEn,
    string SubjectNameAr,
    string TeacherNameEn,
    string TeacherNameAr,
    string ClassroomName);

/// <summary>Timetable for the child's current section(s), grouped client-side by day.</summary>
public sealed record GetPortalTimetableQuery(Guid StudentId) : IRequest<List<PortalTimetableSlotDto>>;

public sealed class GetPortalTimetableHandler(IAppDbContext db, PortalScopeResolver scope)
    : IRequestHandler<GetPortalTimetableQuery, List<PortalTimetableSlotDto>>
{
    public async Task<List<PortalTimetableSlotDto>> Handle(GetPortalTimetableQuery request, CancellationToken cancellationToken)
    {
        await scope.RequireStudentAsync(request.StudentId, cancellationToken);

        var sectionIds = await db.Enrollments.AsNoTracking()
            .Where(enrollment => enrollment.StudentId == request.StudentId
                && enrollment.Status == EnrollmentStatus.Enrolled)
            .Select(enrollment => enrollment.ClassSectionId)
            .ToListAsync(cancellationToken);

        if (sectionIds.Count == 0)
        {
            return [];
        }

        var slots = await db.TimetableSlots.AsNoTracking()
            .Where(slot => sectionIds.Contains(slot.ClassSectionId))
            .ToListAsync(cancellationToken);

        if (slots.Count == 0)
        {
            return [];
        }

        var subjectIds = slots.Select(slot => slot.SubjectId).Distinct().ToList();
        var subjects = await db.Subjects.AsNoTracking()
            .Where(subject => subjectIds.Contains(subject.Id))
            .ToDictionaryAsync(subject => subject.Id, cancellationToken);

        var staffIds = slots.Select(slot => slot.StaffMemberId).Distinct().ToList();
        var staff = await db.StaffMembers.AsNoTracking()
            .Where(member => staffIds.Contains(member.Id))
            .ToDictionaryAsync(member => member.Id, cancellationToken);

        var classroomIds = slots.Select(slot => slot.ClassroomId).Distinct().ToList();
        var classrooms = await db.Classrooms.AsNoTracking()
            .Where(room => classroomIds.Contains(room.Id))
            .ToDictionaryAsync(room => room.Id, cancellationToken);

        return slots
            .OrderBy(slot => slot.DayOfWeek)
            .ThenBy(slot => slot.StartTime)
            .Select(slot =>
            {
                subjects.TryGetValue(slot.SubjectId, out var subject);
                staff.TryGetValue(slot.StaffMemberId, out var teacher);
                classrooms.TryGetValue(slot.ClassroomId, out var classroom);

                return new PortalTimetableSlotDto(
                    slot.DayOfWeek,
                    slot.StartTime.ToString("HH:mm"),
                    slot.EndTime.ToString("HH:mm"),
                    subject?.Code ?? string.Empty,
                    subject?.NameEn ?? string.Empty,
                    subject?.NameAr ?? string.Empty,
                    teacher is null ? string.Empty : $"{teacher.FirstNameEn} {teacher.LastNameEn}".Trim(),
                    teacher is null ? string.Empty : $"{teacher.FirstNameAr} {teacher.LastNameAr}".Trim(),
                    classroom?.Name ?? string.Empty);
            })
            .ToList();
    }
}
