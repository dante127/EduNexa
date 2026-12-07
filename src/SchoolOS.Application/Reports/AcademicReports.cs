using System.Globalization;
using MediatR;
using Microsoft.EntityFrameworkCore;
using SchoolOS.Application.Common;
using SchoolOS.Domain.Attendance;

namespace SchoolOS.Application.Reports;

public sealed record AttendanceReportQuery(
    DateOnly From,
    DateOnly To,
    Guid? GradeLevelId,
    Guid? SectionId,
    Guid? SubjectId,
    int Page = 1,
    int PageSize = 50) : IRequest<ReportTableDto>;

/// <summary>
/// Daily and monthly attendance (brief §K): one row per student for the selected window with
/// the four status counts and the attendance rate. The same handler serves the day view
/// (From = To = date) and the month view (From = first of month, To = last).
/// </summary>
public sealed class AttendanceReportHandler(IAppDbContext db)
    : IRequestHandler<AttendanceReportQuery, ReportTableDto>
{
    public async Task<ReportTableDto> Handle(AttendanceReportQuery request, CancellationToken cancellationToken)
    {
        var lookups = await ReportLookups.LoadAsync(db, cancellationToken);

        var enrollments = db.Enrollments.AsNoTracking()
            .Where(enrollment => enrollment.Status == Domain.Students.EnrollmentStatus.Enrolled);
        if (request.GradeLevelId is Guid gradeId)
        {
            enrollments = enrollments.Where(enrollment => enrollment.GradeLevelId == gradeId);
        }
        if (request.SectionId is Guid sectionId)
        {
            enrollments = enrollments.Where(enrollment => enrollment.ClassSectionId == sectionId);
        }

        var scope = await (
            from enrollment in enrollments
            join student in db.Students.AsNoTracking() on enrollment.StudentId equals student.Id
            select new
            {
                enrollment.StudentId,
                enrollment.GradeLevelId,
                enrollment.ClassSectionId,
                student.StudentNumber,
                student.FirstNameEn,
                student.LastNameEn,
                student.FirstNameAr,
                student.LastNameAr
            })
            .ToListAsync(cancellationToken);

        if (scope.Count == 0)
        {
            return Build([], request);
        }

        var studentIds = scope.Select(row => row.StudentId).Distinct().ToList();

        var recordsQuery = db.AttendanceRecords.AsNoTracking()
            .Where(record => studentIds.Contains(record.StudentId)
                && record.AttendanceDate >= request.From
                && record.AttendanceDate <= request.To);

        if (request.SubjectId is Guid subjectId)
        {
            recordsQuery = recordsQuery.Where(record =>
                db.AttendanceSessions.Any(session =>
                    session.Id == record.AttendanceSessionId && session.SubjectId == subjectId));
        }

        var records = await recordsQuery
            .Select(record => new { record.StudentId, record.Status })
            .ToListAsync(cancellationToken);

        var counts = records
            .GroupBy(record => record.StudentId)
            .ToDictionary(
                group => group.Key,
                group => new
                {
                    Present = group.Count(row => row.Status == AttendanceStatus.Present),
                    Absent = group.Count(row => row.Status == AttendanceStatus.Absent),
                    Late = group.Count(row => row.Status == AttendanceStatus.Late),
                    Excused = group.Count(row => row.Status == AttendanceStatus.Excused)
                });

        var rows = scope.Select(row =>
        {
            counts.TryGetValue(row.StudentId, out var count);
            var present = count?.Present ?? 0;
            var absent = count?.Absent ?? 0;
            var late = count?.Late ?? 0;
            var excused = count?.Excused ?? 0;
            var total = present + absent + late + excused;

            return new Dictionary<string, string?>
            {
                ["studentNumber"] = row.StudentNumber,
                ["nameEn"] = $"{row.FirstNameEn} {row.LastNameEn}".Trim(),
                ["nameAr"] = $"{row.FirstNameAr} {row.LastNameAr}".Trim(),
                ["gradeEn"] = lookups.Grade(row.GradeLevelId, arabic: false),
                ["section"] = lookups.Section(row.ClassSectionId),
                ["present"] = present.ToString(CultureInfo.InvariantCulture),
                ["absent"] = absent.ToString(CultureInfo.InvariantCulture),
                ["late"] = late.ToString(CultureInfo.InvariantCulture),
                ["excused"] = excused.ToString(CultureInfo.InvariantCulture),
                ["total"] = total.ToString(CultureInfo.InvariantCulture),
                ["rate"] = ReportPaging.Percent(present + late + excused, total)
            };
        })
        .OrderBy(row => row["studentNumber"], StringComparer.Ordinal)
        .ToList();

        return Build(rows, request);
    }

    private static ReportTableDto Build(List<Dictionary<string, string?>> rows, AttendanceReportQuery request)
    {
        var window = $"{request.From.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)} → {request.To.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}";
        var titleEn = request.From == request.To ? "Daily attendance" : "Monthly attendance";
        var titleAr = request.From == request.To ? "الحضور اليومي" : "الحضور الشهري";

        return new ReportTableDto(
            "attendance",
            titleEn,
            titleAr,
            window,
            window,
            [
                new ReportColumn("studentNumber", "Student number", "رقم الطالب"),
                new ReportColumn("nameEn", "Name (English)", "الاسم (إنجليزي)"),
                new ReportColumn("nameAr", "Name (Arabic)", "الاسم (عربي)"),
                new ReportColumn("gradeEn", "Grade", "الصف"),
                new ReportColumn("section", "Section", "الشعبة"),
                new ReportColumn("present", "Present", "حاضر", Numeric: true),
                new ReportColumn("absent", "Absent", "غائب", Numeric: true),
                new ReportColumn("late", "Late", "متأخر", Numeric: true),
                new ReportColumn("excused", "Excused", "بعذر", Numeric: true),
                new ReportColumn("total", "Total days", "مجموع الأيام", Numeric: true),
                new ReportColumn("rate", "Attendance rate", "نسبة الحضور", Numeric: true)
            ],
            ReportPaging.Page(rows, new ReportQuery(request.Page, request.PageSize)));
    }
}

public sealed record AcademicPerformanceReportQuery(
    Guid AcademicTermId,
    Guid? GradeLevelId,
    Guid? SectionId,
    int Page = 1,
    int PageSize = 50) : IRequest<ReportTableDto>;

/// <summary>
/// Student academic performance per term (brief §K), derived from the same published
/// <c>TermSubjectResults</c> the portal shows, so a report can never disagree with a report card.
/// </summary>
public sealed class AcademicPerformanceReportHandler(IAppDbContext db)
    : IRequestHandler<AcademicPerformanceReportQuery, ReportTableDto>
{
    public async Task<ReportTableDto> Handle(AcademicPerformanceReportQuery request, CancellationToken cancellationToken)
    {
        var lookups = await ReportLookups.LoadAsync(db, cancellationToken);

        var enrollments = db.Enrollments.AsNoTracking()
            .Where(enrollment => enrollment.Status == Domain.Students.EnrollmentStatus.Enrolled);
        if (request.GradeLevelId is Guid gradeId)
        {
            enrollments = enrollments.Where(enrollment => enrollment.GradeLevelId == gradeId);
        }
        if (request.SectionId is Guid sectionId)
        {
            enrollments = enrollments.Where(enrollment => enrollment.ClassSectionId == sectionId);
        }

        var scope = await (
            from enrollment in enrollments
            join student in db.Students.AsNoTracking() on enrollment.StudentId equals student.Id
            select new
            {
                enrollment.StudentId,
                enrollment.GradeLevelId,
                enrollment.ClassSectionId,
                student.StudentNumber,
                student.FirstNameEn,
                student.LastNameEn,
                student.FirstNameAr,
                student.LastNameAr
            })
            .ToListAsync(cancellationToken);

        if (scope.Count == 0)
        {
            return Build([], request);
        }

        var studentIds = scope.Select(row => row.StudentId).Distinct().ToList();
        var results = await db.TermSubjectResults.AsNoTracking()
            .Where(result => result.AcademicTermId == request.AcademicTermId
                && studentIds.Contains(result.StudentId))
            .ToListAsync(cancellationToken);

        // Newest version per student+subject wins (corrections bump the version).
        var latest = results
            .GroupBy(result => new { result.StudentId, result.SubjectId })
            .Select(group => group.OrderByDescending(result => result.Version).First())
            .ToLookup(result => result.StudentId);

        var rows = scope.Select(student =>
        {
            var mine = latest[student.StudentId].ToList();
            var average = mine.Count == 0 ? 0m : Math.Round(mine.Average(result => result.Average), 2);
            var failed = mine.Count(result => result.Outcome == Domain.Academics.ResultOutcome.Fail);

            return new Dictionary<string, string?>
            {
                ["studentNumber"] = student.StudentNumber,
                ["nameEn"] = $"{student.FirstNameEn} {student.LastNameEn}".Trim(),
                ["nameAr"] = $"{student.FirstNameAr} {student.LastNameAr}".Trim(),
                ["gradeEn"] = lookups.Grade(student.GradeLevelId, arabic: false),
                ["section"] = lookups.Section(student.ClassSectionId),
                ["subjects"] = mine.Count.ToString(CultureInfo.InvariantCulture),
                ["average"] = mine.Count == 0 ? "—" : ReportPaging.Money(average),
                ["failedSubjects"] = failed.ToString(CultureInfo.InvariantCulture),
                ["outcome"] = mine.Count == 0
                    ? "—"
                    : failed == 0 ? nameof(Domain.Academics.ResultOutcome.Pass) : nameof(Domain.Academics.ResultOutcome.Fail)
            };
        })
        .OrderBy(row => row["studentNumber"], StringComparer.Ordinal)
        .ToList();

        return Build(rows, request);
    }

    private static ReportTableDto Build(List<Dictionary<string, string?>> rows, AcademicPerformanceReportQuery request) =>
        new(
            "academic-performance",
            "Academic performance",
            "الأداء الأكاديمي",
            null,
            null,
            [
                new ReportColumn("studentNumber", "Student number", "رقم الطالب"),
                new ReportColumn("nameEn", "Name (English)", "الاسم (إنجليزي)"),
                new ReportColumn("nameAr", "Name (Arabic)", "الاسم (عربي)"),
                new ReportColumn("gradeEn", "Grade", "الصف"),
                new ReportColumn("section", "Section", "الشعبة"),
                new ReportColumn("subjects", "Subjects graded", "عدد المباحث", Numeric: true),
                new ReportColumn("average", "Average", "المعدل", Numeric: true),
                new ReportColumn("failedSubjects", "Failed subjects", "مباحث راسبة", Numeric: true),
                new ReportColumn("outcome", "Outcome", "النتيجة")
            ],
            ReportPaging.Page(rows, new ReportQuery(request.Page, request.PageSize)));
}

public sealed record ClassResultsReportQuery(
    Guid AcademicTermId,
    Guid? GradeLevelId,
    Guid? SectionId,
    int Page = 1,
    int PageSize = 50) : IRequest<ReportTableDto>;

/// <summary>
/// Class and subject results (brief §K): per subject within the term, the class average, the
/// pass rate and the counts behind them.
/// </summary>
public sealed class ClassResultsReportHandler(IAppDbContext db)
    : IRequestHandler<ClassResultsReportQuery, ReportTableDto>
{
    public async Task<ReportTableDto> Handle(ClassResultsReportQuery request, CancellationToken cancellationToken)
    {
        var lookups = await ReportLookups.LoadAsync(db, cancellationToken);

        var enrollments = db.Enrollments.AsNoTracking()
            .Where(enrollment => enrollment.Status == Domain.Students.EnrollmentStatus.Enrolled);
        if (request.GradeLevelId is Guid gradeId)
        {
            enrollments = enrollments.Where(enrollment => enrollment.GradeLevelId == gradeId);
        }
        if (request.SectionId is Guid sectionId)
        {
            enrollments = enrollments.Where(enrollment => enrollment.ClassSectionId == sectionId);
        }

        var studentIds = await enrollments
            .Select(enrollment => enrollment.StudentId)
            .Distinct()
            .ToListAsync(cancellationToken);

        if (studentIds.Count == 0)
        {
            return Build([], request);
        }

        var results = await db.TermSubjectResults.AsNoTracking()
            .Where(result => result.AcademicTermId == request.AcademicTermId
                && studentIds.Contains(result.StudentId))
            .ToListAsync(cancellationToken);

        var latest = results
            .GroupBy(result => new { result.SubjectId, result.StudentId })
            .Select(group => group.OrderByDescending(result => result.Version).First())
            .ToList();

        var rows = latest
            .GroupBy(result => result.SubjectId)
            .Select(group =>
            {
                var graded = group.Count();
                var average = graded == 0 ? 0m : Math.Round(group.Average(result => result.Average), 2);
                var passed = group.Count(result => result.Outcome == Domain.Academics.ResultOutcome.Pass);
                var failed = graded - passed;

                return new Dictionary<string, string?>
                {
                    ["term"] = lookups.Term(request.AcademicTermId),
                    ["subjectEn"] = lookups.Subject(group.Key, arabic: false),
                    ["subjectAr"] = lookups.Subject(group.Key, arabic: true),
                    ["graded"] = graded.ToString(CultureInfo.InvariantCulture),
                    ["average"] = ReportPaging.Money(average),
                    ["passed"] = passed.ToString(CultureInfo.InvariantCulture),
                    ["failed"] = failed.ToString(CultureInfo.InvariantCulture),
                    ["passRate"] = ReportPaging.Percent(passed, graded)
                };
            })
            .OrderBy(row => row["subjectEn"], StringComparer.Ordinal)
            .ToList();

        return Build(rows, request);
    }

    private static ReportTableDto Build(List<Dictionary<string, string?>> rows, ClassResultsReportQuery request) =>
        new(
            "class-results",
            "Class & subject results",
            "نتائج الصفوف والمباحث",
            null,
            null,
            [
                new ReportColumn("term", "Term", "الفصل"),
                new ReportColumn("subjectEn", "Subject (English)", "المبحث (إنجليزي)"),
                new ReportColumn("subjectAr", "Subject (Arabic)", "المبحث (عربي)"),
                new ReportColumn("graded", "Students graded", "عدد الطلاب", Numeric: true),
                new ReportColumn("average", "Average", "المعدل", Numeric: true),
                new ReportColumn("passed", "Passed", "ناجح", Numeric: true),
                new ReportColumn("failed", "Failed", "راسب", Numeric: true),
                new ReportColumn("passRate", "Pass rate", "نسبة النجاح", Numeric: true)
            ],
            ReportPaging.Page(rows, new ReportQuery(request.Page, request.PageSize)));
}
