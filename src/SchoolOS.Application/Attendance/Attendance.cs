using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using SchoolOS.Application.Common;
using SchoolOS.Domain.Attendance;
using SchoolOS.Domain.Structure;

namespace SchoolOS.Application.Attendance;

public sealed record AttendanceSessionDto(
    Guid Id,
    Guid ClassSectionId,
    DateOnly AttendanceDate,
    string SessionType,
    int? PeriodNumber,
    Guid? SubjectId,
    Guid TakenByStaffId,
    DateTimeOffset? LockedAt);

public sealed record CreateAttendanceSessionCommand(
    Guid ClassSectionId,
    DateOnly AttendanceDate,
    string SessionType,
    int? PeriodNumber,
    Guid? SubjectId,
    Guid TakenByStaffId) : IRequest<AttendanceSessionDto>;

public sealed class CreateAttendanceSessionValidator : AbstractValidator<CreateAttendanceSessionCommand>
{
    public CreateAttendanceSessionValidator()
    {
        RuleFor(x => x.SessionType).Must(type => type is "Daily" or "Period")
            .WithMessage("SessionType must be 'Daily' or 'Period'.");
        RuleFor(x => x.PeriodNumber).Must(period => period is null or (>= 1 and <= 12))
            .WithMessage("PeriodNumber must be between 1 and 12.");
        RuleFor(x => x).Must(x => x.SessionType == "Daily"
                ? x.PeriodNumber is null
                : x.PeriodNumber is not null)
            .WithMessage("Daily sessions have no period; period sessions require one.");
    }
}

public sealed class CreateAttendanceSessionHandler(
    IAppDbContext db,
    IAttendanceActor actor) : IRequestHandler<CreateAttendanceSessionCommand, AttendanceSessionDto>
{
    public async Task<AttendanceSessionDto> Handle(
        CreateAttendanceSessionCommand request,
        CancellationToken cancellationToken)
    {
        var school = await db.Schools.SingleAsync(cancellationToken);
        var requestedType = request.SessionType;
        if (school.AttendanceMode != "Both" && school.AttendanceMode != requestedType)
        {
            throw new ConflictException(
                "attendance_mode_disabled",
                $"Attendance mode '{requestedType}' is not enabled for this school.");
        }

        var section = await db.ClassSections
            .SingleOrDefaultAsync(candidate => candidate.Id == request.ClassSectionId, cancellationToken)
            ?? throw new NotFoundException("ClassSection", request.ClassSectionId);

        var staff = await db.StaffMembers
            .SingleOrDefaultAsync(candidate => candidate.Id == request.TakenByStaffId, cancellationToken)
            ?? throw new NotFoundException("StaffMember", request.TakenByStaffId);

        // Teachers may only take attendance for their own assignments; admins may act for any.
        if (!actor.IsPrivileged)
        {
            var linked = staff.UserId == actor.UserId;
            var assigned = await db.TeacherAssignments.AnyAsync(
                assignment => assignment.StaffMemberId == request.TakenByStaffId
                    && assignment.ClassSectionId == request.ClassSectionId,
                cancellationToken);
            if (!linked || !assigned)
            {
                throw new ConflictException(
                    "attendance_scope_violation",
                    "You can only take attendance for sections you are assigned to.");
            }
        }

        if (request.SessionType == "Period")
        {
            if (request.SubjectId is null)
            {
                throw new ConflictException("subject_required", "A period session requires a subject.");
            }

            var assignedSubject = await db.TeacherAssignments.AnyAsync(
                assignment => assignment.StaffMemberId == request.TakenByStaffId
                    && assignment.ClassSectionId == request.ClassSectionId
                    && assignment.SubjectId == request.SubjectId,
                cancellationToken);
            if (!assignedSubject)
            {
                throw new ConflictException(
                    "attendance_scope_violation",
                    "You are not assigned to this subject and section.");
            }
        }

        var sessionType = Enum.Parse<AttendanceSessionType>(request.SessionType);
        var duplicate = await db.AttendanceSessions.AnyAsync(
            session => session.ClassSectionId == request.ClassSectionId
                && session.AttendanceDate == request.AttendanceDate
                && session.SessionType == sessionType
                && session.PeriodNumber == request.PeriodNumber,
            cancellationToken);
        if (duplicate)
        {
            throw new ConflictException("duplicate_attendance_session", "An attendance session already exists for this slot.");
        }

        var entity = new AttendanceSession
        {
            Id = Guid.NewGuid(),
            ClassSectionId = request.ClassSectionId,
            AttendanceDate = request.AttendanceDate,
            SessionType = sessionType,
            PeriodNumber = request.PeriodNumber,
            SubjectId = request.SubjectId,
            TakenByStaffId = request.TakenByStaffId,
            CreatedAt = DateTimeOffset.UtcNow
        };

        db.AttendanceSessions.Add(entity);
        await db.SaveChangesAsync(cancellationToken);
        return ToDto(entity);
    }

    internal static AttendanceSessionDto ToDto(AttendanceSession session) =>
        new(
            session.Id,
            session.ClassSectionId,
            session.AttendanceDate,
            session.SessionType.ToString(),
            session.PeriodNumber,
            session.SubjectId,
            session.TakenByStaffId,
            session.LockedAt);
}

public sealed record ListAttendanceSessionsQuery(
    Guid? ClassSectionId,
    DateOnly? From,
    DateOnly? To) : IRequest<List<AttendanceSessionDto>>;

public sealed class ListAttendanceSessionsHandler(IAppDbContext db)
    : IRequestHandler<ListAttendanceSessionsQuery, List<AttendanceSessionDto>>
{
    public async Task<List<AttendanceSessionDto>> Handle(
        ListAttendanceSessionsQuery request,
        CancellationToken cancellationToken)
    {
        var query = db.AttendanceSessions.AsNoTracking();
        if (request.ClassSectionId is not null)
        {
            query = query.Where(session => session.ClassSectionId == request.ClassSectionId);
        }
        if (request.From is not null)
        {
            query = query.Where(session => session.AttendanceDate >= request.From);
        }
        if (request.To is not null)
        {
            query = query.Where(session => session.AttendanceDate <= request.To);
        }

        var sessions = await query
            .OrderByDescending(session => session.AttendanceDate)
            .ThenBy(session => session.PeriodNumber)
            .ToListAsync(cancellationToken);
        return sessions.Select(CreateAttendanceSessionHandler.ToDto).ToList();
    }
}

/// <summary>Actor information supplied by the API so application rules can enforce scope.</summary>
public interface IAttendanceActor
{
    Guid? UserId { get; }

    /// <summary>Admins/principals can create sessions for any staff member and correct anytime.</summary>
    bool IsPrivileged { get; }
}

public sealed record AttendanceEntry(
    Guid StudentId,
    string Status,
    int? MinutesLate,
    string? Reason,
    string? Note,
    string? CorrectionReason = null);

public sealed record SubmitAttendanceCommand(Guid SessionId, List<AttendanceEntry> Entries) : IRequest<int>;

public sealed class SubmitAttendanceValidator : AbstractValidator<SubmitAttendanceCommand>
{
    public SubmitAttendanceValidator()
    {
        RuleFor(x => x.Entries).NotEmpty();
        RuleForEach(x => x.Entries).ChildRules(entry =>
        {
            entry.RuleFor(x => x.Status).Must(status => status is "Present" or "Absent" or "Late" or "Excused")
                .WithMessage("Unknown attendance status.");
            entry.RuleFor(x => x.MinutesLate).Must(minutes => minutes is null or >= 0);
        });
    }
}

public sealed class SubmitAttendanceHandler(IAppDbContext db, IAttendanceActor actor)
    : IRequestHandler<SubmitAttendanceCommand, int>
{
    public async Task<int> Handle(SubmitAttendanceCommand request, CancellationToken cancellationToken)
    {
        var session = await db.AttendanceSessions
            .SingleOrDefaultAsync(candidate => candidate.Id == request.SessionId, cancellationToken)
            ?? throw new NotFoundException("AttendanceSession", request.SessionId);

        if (session.LockedAt is not null)
        {
            throw new ConflictException("session_locked", "The attendance session is locked.");
        }

        var takenBy = await db.StaffMembers
            .SingleOrDefaultAsync(staff => staff.Id == session.TakenByStaffId, cancellationToken)
            ?? throw new NotFoundException("StaffMember", session.TakenByStaffId);
        if (!actor.IsPrivileged && takenBy.UserId != actor.UserId)
        {
            throw new ConflictException("attendance_scope_violation", "Only the session owner can submit attendance.");
        }

        var studentIds = request.Entries.Select(entry => entry.StudentId).ToList();
        if (studentIds.Count != studentIds.Distinct().Count())
        {
            throw new ConflictException("duplicate_attendance_entry", "A student appears more than once in this submission.");
        }

        var enrolled = await db.Enrollments
            .Where(enrollment => enrollment.ClassSectionId == session.ClassSectionId
                && enrollment.Status == Domain.Students.EnrollmentStatus.Enrolled)
            .Select(enrollment => enrollment.StudentId)
            .ToListAsync(cancellationToken);
        if (studentIds.Any(id => !enrolled.Contains(id)))
        {
            throw new ConflictException("student_not_enrolled", "A submitted student is not enrolled in this section.");
        }

        var existing = await db.AttendanceRecords
            .Where(record => record.AttendanceSessionId == session.Id && studentIds.Contains(record.StudentId))
            .ToListAsync(cancellationToken);

        // Resubmissions overwrite records, so they are corrections: teachers are bound by the
        // configured window and must state why, exactly like the explicit correct endpoint.
        var now = DateTimeOffset.UtcNow;
        if (!actor.IsPrivileged && existing.Count > 0)
        {
            var school = await db.Schools.AsNoTracking().SingleAsync(cancellationToken);
            var window = TimeSpan.FromHours(school.TeacherCorrectionWindowHours);
            if (existing.Any(record => now - record.CreatedAt > window))
            {
                throw new ConflictException(
                    "correction_window_closed",
                    "The teacher correction window has closed.");
            }
            if (request.Entries.Any(entry => string.IsNullOrWhiteSpace(entry.CorrectionReason)))
            {
                throw new ConflictException(
                    "correction_reason_required",
                    "A reason is required when changing submitted attendance.");
            }
        }

        var newlyAbsent = new List<Guid>();
        foreach (var entry in request.Entries)
        {
            var record = existing.SingleOrDefault(candidate => candidate.StudentId == entry.StudentId);
            if (record is null)
            {
                db.AttendanceRecords.Add(new AttendanceRecord
                {
                    Id = Guid.NewGuid(),
                    AttendanceSessionId = session.Id,
                    StudentId = entry.StudentId,
                    AttendanceDate = session.AttendanceDate,
                    Status = Enum.Parse<AttendanceStatus>(entry.Status),
                    MinutesLate = entry.MinutesLate,
                    Reason = entry.Reason,
                    Note = entry.Note,
                    RecordedByStaffId = session.TakenByStaffId,
                    CreatedAt = now
                });

                // Notify only on the first absence for the day; corrections must not re-notify.
                if (entry.Status == "Absent")
                {
                    newlyAbsent.Add(entry.StudentId);
                }
            }
            else
            {
                record.Status = Enum.Parse<AttendanceStatus>(entry.Status);
                record.MinutesLate = entry.MinutesLate;
                record.Reason = entry.Reason;
                record.Note = entry.Note;
                record.CorrectedAt = now;
                record.CorrectedByStaffId = session.TakenByStaffId;
                record.CorrectionReason = entry.CorrectionReason ?? "Resubmitted by session owner";
            }
        }

        // In-app + outbox rows are written in the same transaction; delivery is deferred to the
        // dispatcher so an SMTP outage can never fail attendance submission (Q5).
        foreach (var studentId in newlyAbsent.Distinct())
        {
            await Communication.NotificationDispatch.NotifyStudentGuardiansAsync(
                db,
                studentId,
                Domain.Communication.NotificationKind.Absence,
                "Absence recorded",
                "تم تسجيل غياب",
                $"An absence was recorded for {session.AttendanceDate:yyyy-MM-dd}.",
                $"تم تسجيل غياب بتاريخ {session.AttendanceDate:yyyy-MM-dd}.",
                "/portal/attendance",
                cancellationToken);
        }

        await db.SaveChangesAsync(cancellationToken);
        return request.Entries.Count;
    }
}

public sealed record CorrectAttendanceCommand(
    Guid RecordId,
    string Status,
    int? MinutesLate,
    string Reason) : IRequest<AttendanceRecordDto>;

public sealed class CorrectAttendanceValidator : AbstractValidator<CorrectAttendanceCommand>
{
    public CorrectAttendanceValidator()
    {
        RuleFor(x => x.Status).Must(status => status is "Present" or "Absent" or "Late" or "Excused")
            .WithMessage("Unknown attendance status.");
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(300);
        RuleFor(x => x.MinutesLate).Must(minutes => minutes is null or >= 0);
    }
}

public sealed class CorrectAttendanceHandler(IAppDbContext db, IAttendanceActor actor)
    : IRequestHandler<CorrectAttendanceCommand, AttendanceRecordDto>
{
    public async Task<AttendanceRecordDto> Handle(
        CorrectAttendanceCommand request,
        CancellationToken cancellationToken)
    {
        var record = await db.AttendanceRecords
            .SingleOrDefaultAsync(candidate => candidate.Id == request.RecordId, cancellationToken)
            ?? throw new NotFoundException("AttendanceRecord", request.RecordId);

        var school = await db.Schools.SingleAsync(cancellationToken);
        if (!actor.IsPrivileged)
        {
            var staff = actor.UserId is Guid userId
                ? await db.StaffMembers.SingleOrDefaultAsync(
                    candidate => candidate.UserId == userId, cancellationToken)
                : null;
            if (staff is null)
            {
                throw new ConflictException("correction_not_allowed", "No staff profile is linked to this account.");
            }

            if (record.RecordedByStaffId != staff.Id)
            {
                throw new ConflictException("correction_not_allowed", "You may only correct records you recorded.");
            }

            if (DateTimeOffset.UtcNow - record.CreatedAt
                > TimeSpan.FromHours(school.TeacherCorrectionWindowHours))
            {
                throw new ConflictException(
                    "correction_window_closed",
                    "The teacher correction window has closed.");
            }
        }

        var correctingStaffId = actor.IsPrivileged
            ? null
            : await db.StaffMembers.Where(staff => staff.UserId == actor.UserId)
                .Select(staff => (Guid?)staff.Id).SingleOrDefaultAsync(cancellationToken);

        record.Status = Enum.Parse<AttendanceStatus>(request.Status);
        record.MinutesLate = request.MinutesLate;
        record.CorrectedAt = DateTimeOffset.UtcNow;
        record.CorrectedByStaffId = correctingStaffId;
        record.CorrectionReason = request.Reason;

        await db.SaveChangesAsync(cancellationToken);
        return AttendanceRecordDto.From(record);
    }
}

public sealed record AttendanceRecordDto(
    Guid Id,
    Guid AttendanceSessionId,
    Guid StudentId,
    DateOnly AttendanceDate,
    string Status,
    int? MinutesLate,
    string? Reason,
    DateTimeOffset? CorrectedAt,
    string? CorrectionReason)
{
    public static AttendanceRecordDto From(AttendanceRecord record) =>
        new(
            record.Id,
            record.AttendanceSessionId,
            record.StudentId,
            record.AttendanceDate,
            record.Status.ToString(),
            record.MinutesLate,
            record.Reason,
            record.CorrectedAt,
            record.CorrectionReason);
}

public sealed record ListSessionRecordsQuery(Guid SessionId) : IRequest<List<AttendanceRecordDto>>;

public sealed class ListSessionRecordsHandler(IAppDbContext db)
    : IRequestHandler<ListSessionRecordsQuery, List<AttendanceRecordDto>>
{
    public async Task<List<AttendanceRecordDto>> Handle(
        ListSessionRecordsQuery request,
        CancellationToken cancellationToken) =>
        await db.AttendanceRecords.AsNoTracking()
            .Where(record => record.AttendanceSessionId == request.SessionId)
            .Select(record => new AttendanceRecordDto(
                record.Id,
                record.AttendanceSessionId,
                record.StudentId,
                record.AttendanceDate,
                record.Status.ToString(),
                record.MinutesLate,
                record.Reason,
                record.CorrectedAt,
                record.CorrectionReason))
            .ToListAsync(cancellationToken);
}

public sealed record StaffAttendanceEntryDto(
    Guid StaffMemberId,
    string Status,
    string? Note);

public sealed record SubmitStaffAttendanceCommand(DateOnly AttendanceDate, List<StaffAttendanceEntryDto> Entries)
    : IRequest<int>;

public sealed class SubmitStaffAttendanceValidator : AbstractValidator<SubmitStaffAttendanceCommand>
{
    public SubmitStaffAttendanceValidator()
    {
        RuleFor(x => x.Entries).NotEmpty();
        RuleForEach(x => x.Entries).ChildRules(entry =>
        {
            entry.RuleFor(x => x.Status).Must(status => status is "Present" or "Absent" or "Late" or "Excused")
                .WithMessage("Unknown attendance status.");
            entry.RuleFor(x => x.Note).MaximumLength(300);
        });
    }
}

public sealed class SubmitStaffAttendanceHandler(IAppDbContext db, IAttendanceActor actor)
    : IRequestHandler<SubmitStaffAttendanceCommand, int>
{
    public async Task<int> Handle(SubmitStaffAttendanceCommand request, CancellationToken cancellationToken)
    {
        var school = await db.Schools.SingleAsync(cancellationToken);
        if (!school.StaffAttendanceEnabled)
        {
            throw new ConflictException("staff_attendance_disabled", "Staff attendance is not enabled for this school.");
        }
        if (!actor.IsPrivileged)
        {
            throw new ConflictException("correction_not_allowed", "Only administrators can record staff attendance.");
        }

        var staffIds = request.Entries.Select(entry => entry.StaffMemberId).ToList();
        if (staffIds.Count != staffIds.Distinct().Count())
        {
            throw new ConflictException("duplicate_attendance_entry", "A staff member appears more than once.");
        }

        var existing = await db.StaffAttendanceRecords
            .Where(record => record.AttendanceDate == request.AttendanceDate && staffIds.Contains(record.StaffMemberId))
            .ToListAsync(cancellationToken);

        var recorderId = actor.UserId is Guid userId
            ? await db.StaffMembers.Where(staff => staff.UserId == userId)
                .Select(staff => (Guid?)staff.Id).SingleOrDefaultAsync(cancellationToken)
            : null;

        var now = DateTimeOffset.UtcNow;
        foreach (var entry in request.Entries)
        {
            var record = existing.SingleOrDefault(candidate => candidate.StaffMemberId == entry.StaffMemberId);
            if (record is null)
            {
                db.StaffAttendanceRecords.Add(new StaffAttendanceRecord
                {
                    Id = Guid.NewGuid(),
                    StaffMemberId = entry.StaffMemberId,
                    AttendanceDate = request.AttendanceDate,
                    Status = Enum.Parse<AttendanceStatus>(entry.Status),
                    Note = entry.Note,
                    RecordedByStaffId = recorderId,
                    CreatedAt = now
                });
            }
            else
            {
                record.Status = Enum.Parse<AttendanceStatus>(entry.Status);
                record.Note = entry.Note;
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        return request.Entries.Count;
    }
}

public sealed record ListStaffAttendanceQuery(DateOnly From, DateOnly To) : IRequest<List<StaffAttendanceDto>>;

public sealed record StaffAttendanceDto(
    Guid StaffMemberId,
    string EmployeeNumber,
    string DisplayName,
    DateOnly AttendanceDate,
    string Status,
    string? Note);

public sealed class ListStaffAttendanceHandler(IAppDbContext db)
    : IRequestHandler<ListStaffAttendanceQuery, List<StaffAttendanceDto>>
{
    public async Task<List<StaffAttendanceDto>> Handle(
        ListStaffAttendanceQuery request,
        CancellationToken cancellationToken) =>
        await (
            from record in db.StaffAttendanceRecords.AsNoTracking()
            where record.AttendanceDate >= request.From && record.AttendanceDate <= request.To
            join staff in db.StaffMembers.AsNoTracking() on record.StaffMemberId equals staff.Id
            orderby record.AttendanceDate, staff.EmployeeNumber
            select new StaffAttendanceDto(
                staff.Id,
                staff.EmployeeNumber,
                staff.FirstNameEn + " " + staff.LastNameEn,
                record.AttendanceDate,
                record.Status.ToString(),
                record.Note)
        ).ToListAsync(cancellationToken);
}

public sealed record AttendanceSummaryDto(
    Guid StudentId,
    int Present,
    int Absent,
    int Late,
    int Excused,
    int Total);

public sealed record GetStudentAttendanceSummaryQuery(Guid StudentId, DateOnly From, DateOnly To)
    : IRequest<AttendanceSummaryDto>;

public sealed class GetStudentAttendanceSummaryHandler(IAppDbContext db)
    : IRequestHandler<GetStudentAttendanceSummaryQuery, AttendanceSummaryDto>
{
    public async Task<AttendanceSummaryDto> Handle(
        GetStudentAttendanceSummaryQuery request,
        CancellationToken cancellationToken)
    {
        var rows = await db.AttendanceRecords.AsNoTracking()
            .Where(record => record.StudentId == request.StudentId
                && record.AttendanceDate >= request.From
                && record.AttendanceDate <= request.To)
            .GroupBy(record => record.Status)
            .Select(group => new { Status = group.Key, Count = group.Count() })
            .ToListAsync(cancellationToken);

        int Count(AttendanceStatus status) =>
            rows.SingleOrDefault(row => row.Status == status)?.Count ?? 0;

        return new AttendanceSummaryDto(
            request.StudentId,
            Count(AttendanceStatus.Present),
            Count(AttendanceStatus.Absent),
            Count(AttendanceStatus.Late),
            Count(AttendanceStatus.Excused),
            rows.Sum(row => row.Count));
    }
}
