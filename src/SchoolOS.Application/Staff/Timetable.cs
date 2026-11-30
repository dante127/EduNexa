using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using SchoolOS.Application.Common;
using SchoolOS.Domain.Structure;

namespace SchoolOS.Application.Staff;

public sealed record TimetableSlotDto(
    Guid Id,
    Guid AcademicYearId,
    Guid AcademicTermId,
    Guid ClassSectionId,
    Guid SubjectId,
    Guid StaffMemberId,
    Guid ClassroomId,
    int DayOfWeek,
    TimeOnly StartTime,
    TimeOnly EndTime);

public sealed record ListTimetableSlotsQuery(
    Guid? AcademicYearId,
    Guid? AcademicTermId,
    Guid? ClassSectionId,
    Guid? StaffMemberId) : IRequest<List<TimetableSlotDto>>;

public sealed class ListTimetableSlotsHandler(IAppDbContext db)
    : IRequestHandler<ListTimetableSlotsQuery, List<TimetableSlotDto>>
{
    public async Task<List<TimetableSlotDto>> Handle(
        ListTimetableSlotsQuery request,
        CancellationToken cancellationToken)
    {
        var query = db.TimetableSlots.AsNoTracking();

        if (request.AcademicYearId is not null)
        {
            query = query.Where(slot => slot.AcademicYearId == request.AcademicYearId);
        }

        if (request.AcademicTermId is not null)
        {
            query = query.Where(slot => slot.AcademicTermId == request.AcademicTermId);
        }

        if (request.ClassSectionId is not null)
        {
            query = query.Where(slot => slot.ClassSectionId == request.ClassSectionId);
        }

        if (request.StaffMemberId is not null)
        {
            query = query.Where(slot => slot.StaffMemberId == request.StaffMemberId);
        }

        var slots = await query
            .OrderBy(slot => slot.DayOfWeek)
            .ThenBy(slot => slot.StartTime)
            .ToListAsync(cancellationToken);

        return slots.Select(ToDto).ToList();
    }

    internal static TimetableSlotDto ToDto(TimetableSlot slot) =>
        new(
            slot.Id,
            slot.AcademicYearId,
            slot.AcademicTermId,
            slot.ClassSectionId,
            slot.SubjectId,
            slot.StaffMemberId,
            slot.ClassroomId,
            slot.DayOfWeek,
            slot.StartTime,
            slot.EndTime);
}

public sealed record CreateTimetableSlotCommand(
    Guid AcademicYearId,
    Guid AcademicTermId,
    Guid ClassSectionId,
    Guid SubjectId,
    Guid StaffMemberId,
    Guid ClassroomId,
    int DayOfWeek,
    TimeOnly StartTime,
    TimeOnly EndTime) : IRequest<TimetableSlotDto>;

public sealed class CreateTimetableSlotValidator : AbstractValidator<CreateTimetableSlotCommand>
{
    public CreateTimetableSlotValidator()
    {
        RuleFor(x => x.DayOfWeek).InclusiveBetween(0, 6);
        RuleFor(x => x).Must(x => x.EndTime > x.StartTime)
            .WithMessage("The end time must be after the start time.");
    }
}

public sealed class CreateTimetableSlotHandler(IAppDbContext db)
    : IRequestHandler<CreateTimetableSlotCommand, TimetableSlotDto>
{
    public async Task<TimetableSlotDto> Handle(
        CreateTimetableSlotCommand request,
        CancellationToken cancellationToken)
    {
        var year = await db.AcademicYears
            .SingleOrDefaultAsync(candidate => candidate.Id == request.AcademicYearId, cancellationToken)
            ?? throw new NotFoundException("AcademicYear", request.AcademicYearId);

        var term = await db.AcademicTerms
            .SingleOrDefaultAsync(candidate => candidate.Id == request.AcademicTermId, cancellationToken)
            ?? throw new NotFoundException("AcademicTerm", request.AcademicTermId);

        if (term.AcademicYearId != request.AcademicYearId)
        {
            throw new ConflictException("term_year_mismatch", "The term does not belong to the academic year.");
        }

        var section = await db.ClassSections
            .SingleOrDefaultAsync(candidate => candidate.Id == request.ClassSectionId, cancellationToken)
            ?? throw new NotFoundException("ClassSection", request.ClassSectionId);

        if (section.AcademicYearId != request.AcademicYearId)
        {
            throw new ConflictException("section_year_mismatch", "The section does not belong to the academic year.");
        }

        var staffExists = await db.StaffMembers.AnyAsync(
            staff => staff.Id == request.StaffMemberId, cancellationToken);
        if (!staffExists)
        {
            throw new NotFoundException("StaffMember", request.StaffMemberId);
        }

        var subjectExists = await db.Subjects.AnyAsync(
            subject => subject.Id == request.SubjectId, cancellationToken);
        if (!subjectExists)
        {
            throw new NotFoundException("Subject", request.SubjectId);
        }

        var classroomExists = await db.Classrooms.AnyAsync(
            classroom => classroom.Id == request.ClassroomId, cancellationToken);
        if (!classroomExists)
        {
            throw new NotFoundException("Classroom", request.ClassroomId);
        }

        // The teacher must be assigned to this subject and section for the year
        // (docs/database-design.md A5: eligibility drives timetable scope).
        var assigned = await db.TeacherAssignments.AnyAsync(
            assignment => assignment.AcademicYearId == request.AcademicYearId
                && assignment.StaffMemberId == request.StaffMemberId
                && assignment.SubjectId == request.SubjectId
                && assignment.ClassSectionId == request.ClassSectionId,
            cancellationToken);
        if (!assigned)
        {
            throw new ConflictException(
                "teacher_not_assigned",
                "The staff member is not assigned to this subject and section for the academic year.");
        }

        // Friendly checks before the DB exclusion constraints. Gaps are acceptable as a
        // backstop for concurrent inserts, but these give callers a useful error code.
        var overlapping = await db.TimetableSlots.AnyAsync(
            slot => slot.AcademicTermId == request.AcademicTermId
                && slot.DayOfWeek == request.DayOfWeek
                && slot.StartTime < request.EndTime
                && slot.EndTime > request.StartTime
                && (slot.StaffMemberId == request.StaffMemberId
                    || slot.ClassroomId == request.ClassroomId
                    || slot.ClassSectionId == request.ClassSectionId),
            cancellationToken);
        if (overlapping)
        {
            throw new ConflictException(
                "timetable_overlap",
                "This slot overlaps an existing slot for the teacher, classroom, or section.");
        }

        var entity = new TimetableSlot
        {
            Id = Guid.NewGuid(),
            AcademicYearId = request.AcademicYearId,
            AcademicTermId = request.AcademicTermId,
            ClassSectionId = request.ClassSectionId,
            SubjectId = request.SubjectId,
            StaffMemberId = request.StaffMemberId,
            ClassroomId = request.ClassroomId,
            DayOfWeek = request.DayOfWeek,
            StartTime = request.StartTime,
            EndTime = request.EndTime
        };

        // The DB exclusion constraints are the concurrency backstop; a race that slips past
        // the check above surfaces as a 409 from the exception handler.
        db.TimetableSlots.Add(entity);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            throw new ConflictException(
                "timetable_overlap",
                "This slot overlaps an existing slot for the teacher, classroom, or section.");
        }

        return ListTimetableSlotsHandler.ToDto(entity);
    }
}

public sealed record DeleteTimetableSlotCommand(Guid Id) : IRequest;

public sealed class DeleteTimetableSlotHandler(IAppDbContext db)
    : IRequestHandler<DeleteTimetableSlotCommand>
{
    public async Task Handle(DeleteTimetableSlotCommand request, CancellationToken cancellationToken)
    {
        var slot = await db.TimetableSlots
            .SingleOrDefaultAsync(candidate => candidate.Id == request.Id, cancellationToken)
            ?? throw new NotFoundException("TimetableSlot", request.Id);

        db.TimetableSlots.Remove(slot);
        await db.SaveChangesAsync(cancellationToken);
    }
}

/// <summary>One row per staff member: assigned subjects and total weekly periods.</summary>
public sealed record StaffWorkloadDto(
    Guid StaffMemberId,
    string EmployeeNumber,
    string DisplayName,
    int AssignmentCount,
    int PeriodsPerWeek);

public sealed record ListStaffWorkloadQuery(Guid AcademicYearId) : IRequest<List<StaffWorkloadDto>>;

public sealed class ListStaffWorkloadHandler(IAppDbContext db)
    : IRequestHandler<ListStaffWorkloadQuery, List<StaffWorkloadDto>>
{
    public async Task<List<StaffWorkloadDto>> Handle(
        ListStaffWorkloadQuery request,
        CancellationToken cancellationToken)
    {
        // Count assignments (teaching eligibility) and timetable slots as periods per week
        // (docs/implementation-plan.md M4 exit: workload matches timetable). Correlated
        // Count() calls translate to scalar subqueries; `let` bindings of IQueryable do not.
        var rows = await (
            from staff in db.StaffMembers.AsNoTracking()
            where staff.Status == Domain.Staff.StaffStatus.Active
            select new StaffWorkloadDto(
                staff.Id,
                staff.EmployeeNumber,
                staff.FirstNameEn + " " + staff.LastNameEn,
                db.TeacherAssignments.Count(assignment =>
                    assignment.StaffMemberId == staff.Id
                    && assignment.AcademicYearId == request.AcademicYearId),
                db.TimetableSlots.Count(slot =>
                    slot.StaffMemberId == staff.Id
                    && slot.AcademicYearId == request.AcademicYearId))
        ).ToListAsync(cancellationToken);

        return rows.OrderByDescending(row => row.PeriodsPerWeek).ToList();
    }
}
