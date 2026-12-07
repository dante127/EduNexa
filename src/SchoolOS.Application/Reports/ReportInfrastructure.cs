using System.Globalization;
using MediatR;
using Microsoft.EntityFrameworkCore;
using SchoolOS.Application.Common;
using SchoolOS.Domain.Students;

namespace SchoolOS.Application.Reports;

/// <summary>
/// Shared paging/filter envelope for every report. Reports are always paginated and always
/// bounded (docs/requirements.md §5 "Performance"), so an export can only ever contain what a
/// caller could page through with the same filter.
/// </summary>
public sealed record ReportQuery(int Page = 1, int PageSize = 50)
{
    public int SafePage => Page < 1 ? 1 : Page;

    public int SafePageSize => PageSize is < 1 or > 200 ? 50 : PageSize;
}

public sealed record ReportColumn(string Key, string LabelEn, string LabelAr, bool Numeric = false);

/// <summary>One report table: a stable column list plus the rows keyed by column key.</summary>
public sealed record ReportTableDto(
    string Key,
    string TitleEn,
    string TitleAr,
    string? SubtitleEn,
    string? SubtitleAr,
    List<ReportColumn> Columns,
    PagedResult<Dictionary<string, string?>> Rows);

public sealed record ReportFilterOptionsDto(
    List<IdNameDto> AcademicYears,
    List<IdNameDto> Terms,
    List<IdNameDto> GradeLevels,
    List<IdNameDto> Sections,
    List<IdNameDto> Subjects);

public sealed record IdNameDto(Guid Id, string Name, string NameAr);

public sealed record GetReportFiltersQuery : IRequest<ReportFilterOptionsDto>;

public sealed class GetReportFiltersHandler(IAppDbContext db)
    : IRequestHandler<GetReportFiltersQuery, ReportFilterOptionsDto>
{
    public async Task<ReportFilterOptionsDto> Handle(GetReportFiltersQuery request, CancellationToken cancellationToken)
    {
        var years = await db.AcademicYears.AsNoTracking()
            .OrderByDescending(year => year.StartDate)
            .Select(year => new IdNameDto(year.Id, year.Name, year.Name))
            .ToListAsync(cancellationToken);

        var terms = await db.AcademicTerms.AsNoTracking()
            .OrderBy(term => term.Sequence)
            .Select(term => new IdNameDto(term.Id, term.Name, term.Name))
            .ToListAsync(cancellationToken);

        var grades = await db.GradeLevels.AsNoTracking()
            .OrderBy(level => level.Sequence)
            .Select(level => new IdNameDto(level.Id, level.NameEn, level.NameAr))
            .ToListAsync(cancellationToken);

        var sections = await db.ClassSections.AsNoTracking()
            .OrderBy(section => section.Name)
            .Select(section => new IdNameDto(section.Id, section.Name, section.Name))
            .ToListAsync(cancellationToken);

        var subjects = await db.Subjects.AsNoTracking()
            .OrderBy(subject => subject.Code)
            .Select(subject => new IdNameDto(subject.Id, subject.NameEn, subject.NameAr))
            .ToListAsync(cancellationToken);

        return new ReportFilterOptionsDto(years, terms, grades, sections, subjects);
    }
}

/// <summary>Shared lookups so each report does not re-query the same dictionaries.</summary>
internal sealed class ReportLookups
{
    public required Dictionary<Guid, string> GradeNamesEn { get; init; }

    public required Dictionary<Guid, string> GradeNamesAr { get; init; }

    public required Dictionary<Guid, string> SectionNames { get; init; }

    public required Dictionary<Guid, string> SubjectNamesEn { get; init; }

    public required Dictionary<Guid, string> SubjectNamesAr { get; init; }

    public required Dictionary<Guid, string> TermNames { get; init; }

    public required Dictionary<Guid, string> StaffNamesEn { get; init; }

    public required Dictionary<Guid, string> StaffNamesAr { get; init; }

    public static async Task<ReportLookups> LoadAsync(IAppDbContext db, CancellationToken cancellationToken)
    {
        var grades = await db.GradeLevels.AsNoTracking()
            .Select(level => new { level.Id, level.NameEn, level.NameAr })
            .ToListAsync(cancellationToken);
        var sections = await db.ClassSections.AsNoTracking()
            .Select(section => new { section.Id, section.Name })
            .ToListAsync(cancellationToken);
        var subjects = await db.Subjects.AsNoTracking()
            .Select(subject => new { subject.Id, subject.NameEn, subject.NameAr })
            .ToListAsync(cancellationToken);
        var terms = await db.AcademicTerms.AsNoTracking()
            .Select(term => new { term.Id, term.Name })
            .ToListAsync(cancellationToken);
        var staff = await db.StaffMembers.AsNoTracking()
            .Select(member => new
            {
                member.Id,
                En = member.FirstNameEn + " " + member.LastNameEn,
                Ar = member.FirstNameAr + " " + member.LastNameAr
            })
            .ToListAsync(cancellationToken);

        return new ReportLookups
        {
            GradeNamesEn = grades.ToDictionary(row => row.Id, row => row.NameEn),
            GradeNamesAr = grades.ToDictionary(row => row.Id, row => row.NameAr),
            SectionNames = sections.ToDictionary(row => row.Id, row => row.Name),
            SubjectNamesEn = subjects.ToDictionary(row => row.Id, row => row.NameEn),
            SubjectNamesAr = subjects.ToDictionary(row => row.Id, row => row.NameAr),
            TermNames = terms.ToDictionary(row => row.Id, row => row.Name),
            StaffNamesEn = staff.ToDictionary(row => row.Id, row => row.En),
            StaffNamesAr = staff.ToDictionary(row => row.Id, row => row.Ar)
        };
    }

    public string Grade(Guid id, bool arabic) =>
        (arabic ? GradeNamesAr : GradeNamesEn).TryGetValue(id, out var name) ? name : string.Empty;

    public string Section(Guid id) => SectionNames.TryGetValue(id, out var name) ? name : string.Empty;

    public string Subject(Guid id, bool arabic) =>
        (arabic ? SubjectNamesAr : SubjectNamesEn).TryGetValue(id, out var name) ? name : string.Empty;

    public string Term(Guid id) => TermNames.TryGetValue(id, out var name) ? name : string.Empty;

    public string Staff(Guid id, bool arabic) =>
        (arabic ? StaffNamesAr : StaffNamesEn).TryGetValue(id, out var name) ? name : string.Empty;
}

internal static class ReportPaging
{
    /// <summary>
    /// Pages an in-memory projection. Reports aggregate across tables (enrolments, invoices,
    /// allocations) where a single SQL page would need a hand-written CTE; the row set is
    /// already bounded by the academic year/term filter, so paging here stays cheap.
    /// </summary>
    public static PagedResult<Dictionary<string, string?>> Page(
        List<Dictionary<string, string?>> rows,
        ReportQuery query)
    {
        var total = rows.Count;
        var items = rows
            .Skip((query.SafePage - 1) * query.SafePageSize)
            .Take(query.SafePageSize)
            .ToList();

        return new PagedResult<Dictionary<string, string?>>(items, query.SafePage, query.SafePageSize, total);
    }

    public static string Money(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);

    public static string Percent(int part, int whole) =>
        whole == 0 ? "—" : (part * 100.0 / whole).ToString("0.0", CultureInfo.InvariantCulture) + "%";
}

public sealed record EnrollmentReportQuery(
    Guid? AcademicYearId,
    Guid? GradeLevelId,
    Guid? SectionId,
    string? Status,
    string? Search,
    int Page = 1,
    int PageSize = 50) : IRequest<ReportTableDto>;

/// <summary>
/// Student enrollment roster (brief §K "student enrollment"): one row per enrollment with the
/// student's number, name, grade/section, status and dates.
/// </summary>
public sealed class EnrollmentReportHandler(IAppDbContext db)
    : IRequestHandler<EnrollmentReportQuery, ReportTableDto>
{
    public async Task<ReportTableDto> Handle(EnrollmentReportQuery request, CancellationToken cancellationToken)
    {
        var lookups = await ReportLookups.LoadAsync(db, cancellationToken);

        var query = from enrollment in db.Enrollments.AsNoTracking()
                    join student in db.Students.AsNoTracking() on enrollment.StudentId equals student.Id
                    select new
                    {
                        enrollment.AcademicYearId,
                        enrollment.GradeLevelId,
                        enrollment.ClassSectionId,
                        EnrollmentStatus = enrollment.Status,
                        enrollment.StartDate,
                        enrollment.EndDate,
                        student.StudentNumber,
                        student.FirstNameEn,
                        student.LastNameEn,
                        student.FirstNameAr,
                        student.LastNameAr,
                        StudentStatus = student.Status
                    };

        if (request.AcademicYearId is Guid yearId)
        {
            query = query.Where(row => row.AcademicYearId == yearId);
        }

        if (request.GradeLevelId is Guid gradeId)
        {
            query = query.Where(row => row.GradeLevelId == gradeId);
        }

        if (request.SectionId is Guid sectionId)
        {
            query = query.Where(row => row.ClassSectionId == sectionId);
        }

        if (!string.IsNullOrWhiteSpace(request.Status)
            && Enum.TryParse<EnrollmentStatus>(request.Status, out var status))
        {
            query = query.Where(row => row.EnrollmentStatus == status);
        }

        var search = request.Search?.Trim().ToLowerInvariant();
        if (!string.IsNullOrEmpty(search))
        {
            query = query.Where(row =>
                row.StudentNumber.ToLower().Contains(search)
                || row.FirstNameEn.ToLower().Contains(search)
                || row.LastNameEn.ToLower().Contains(search)
                || row.FirstNameAr.ToLower().Contains(search)
                || row.LastNameAr.ToLower().Contains(search));
        }

        var page = request.Page < 1 ? 1 : request.Page;
        var pageSize = request.PageSize is < 1 or > 200 ? 50 : request.PageSize;

        // Enrollment is a single join, so the database pages it directly instead of
        // materializing the whole roster in memory (docs/requirements.md §5 "Performance").
        var total = await query.CountAsync(cancellationToken);
        var data = await query
            .OrderBy(row => row.StudentNumber)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        var rows = data.Select(row => new Dictionary<string, string?>
        {
            ["studentNumber"] = row.StudentNumber,
            ["nameEn"] = $"{row.FirstNameEn} {row.LastNameEn}".Trim(),
            ["nameAr"] = $"{row.FirstNameAr} {row.LastNameAr}".Trim(),
            ["gradeEn"] = lookups.Grade(row.GradeLevelId, arabic: false),
            ["section"] = lookups.Section(row.ClassSectionId),
            ["status"] = row.EnrollmentStatus.ToString(),
            ["studentStatus"] = row.StudentStatus.ToString(),
            ["startDate"] = row.StartDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["endDate"] = row.EndDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
        }).ToList();

        return new ReportTableDto(
            "enrollment",
            "Student enrollment",
            "تسجيل الطلاب",
            null,
            null,
            [
                new ReportColumn("studentNumber", "Student number", "رقم الطالب"),
                new ReportColumn("nameEn", "Name (English)", "الاسم (إنجليزي)"),
                new ReportColumn("nameAr", "Name (Arabic)", "الاسم (عربي)"),
                new ReportColumn("gradeEn", "Grade", "الصف"),
                new ReportColumn("section", "Section", "الشعبة"),
                new ReportColumn("status", "Enrollment status", "حالة التسجيل"),
                new ReportColumn("startDate", "Start date", "تاريخ البداية"),
                new ReportColumn("endDate", "End date", "تاريخ النهاية")
            ],
            new PagedResult<Dictionary<string, string?>>(rows, page, pageSize, total));
    }
}
