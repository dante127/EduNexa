using System.Globalization;
using MediatR;
using Microsoft.EntityFrameworkCore;
using SchoolOS.Application.Common;
using SchoolOS.Domain.Finance;
using SchoolOS.Domain.Staff;
using SchoolOS.Domain.Students;

namespace SchoolOS.Application.Reports;

public sealed record FeeCollectionReportQuery(
    Guid AcademicYearId,
    DateOnly From,
    DateOnly To,
    string? Method,
    int Page = 1,
    int PageSize = 50) : IRequest<ReportTableDto>;

/// <summary>
/// Fee collection (brief §K): every posted payment in the window with its student, method and
/// allocation state. Voided payments are excluded because they never collected money.
/// </summary>
public sealed class FeeCollectionReportHandler(IAppDbContext db)
    : IRequestHandler<FeeCollectionReportQuery, ReportTableDto>
{
    public async Task<ReportTableDto> Handle(FeeCollectionReportQuery request, CancellationToken cancellationToken)
    {
        var lookups = await ReportLookups.LoadAsync(db, cancellationToken);

        var payments = db.Payments.AsNoTracking()
            .Where(payment => payment.Status == PaymentStatus.Posted
                && payment.ReceivedDate >= request.From
                && payment.ReceivedDate <= request.To);

        if (!string.IsNullOrWhiteSpace(request.Method))
        {
            var method = request.Method.Trim();
            payments = payments.Where(payment => payment.Method == method);
        }

        var list = await payments.ToListAsync(cancellationToken);
        if (list.Count == 0)
        {
            return Build([], request);
        }

        var paymentIds = list.Select(payment => payment.Id).ToList();
        var allocated = await db.PaymentAllocations.AsNoTracking()
            .Where(allocation => paymentIds.Contains(allocation.PaymentId))
            .GroupBy(allocation => allocation.PaymentId)
            .Select(group => new { PaymentId = group.Key, Amount = group.Sum(row => row.Amount) })
            .ToDictionaryAsync(row => row.PaymentId, row => row.Amount, cancellationToken);

        var studentIds = list.Select(payment => payment.StudentId).Distinct().ToList();
        var students = await db.Students.AsNoTracking()
            .Where(student => studentIds.Contains(student.Id))
            .Select(student => new
            {
                student.Id,
                student.StudentNumber,
                En = student.FirstNameEn + " " + student.LastNameEn,
                Ar = student.FirstNameAr + " " + student.LastNameAr
            })
            .ToDictionaryAsync(row => row.Id, cancellationToken);

        var enrollments = await db.Enrollments.AsNoTracking()
            .Where(enrollment => studentIds.Contains(enrollment.StudentId)
                && enrollment.AcademicYearId == request.AcademicYearId)
            .Select(enrollment => new
            {
                enrollment.StudentId,
                enrollment.GradeLevelId,
                enrollment.ClassSectionId,
                enrollment.Status
            })
            .ToListAsync(cancellationToken);

        var rows = list
            .OrderByDescending(payment => payment.ReceivedDate)
            .ThenBy(payment => payment.Reference, StringComparer.Ordinal)
            .Select(payment =>
            {
                students.TryGetValue(payment.StudentId, out var student);
                var enrollment = enrollments
                    .FirstOrDefault(row => row.StudentId == payment.StudentId
                        && row.Status == EnrollmentStatus.Enrolled)
                    ?? enrollments.FirstOrDefault(row => row.StudentId == payment.StudentId);
                var paid = allocated.GetValueOrDefault(payment.Id);

                return new Dictionary<string, string?>
                {
                    ["reference"] = payment.Reference,
                    ["receivedDate"] = payment.ReceivedDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    ["studentNumber"] = student?.StudentNumber ?? string.Empty,
                    ["nameEn"] = student?.En ?? string.Empty,
                    ["nameAr"] = student?.Ar ?? string.Empty,
                    ["gradeEn"] = enrollment is null ? string.Empty : lookups.Grade(enrollment.GradeLevelId, arabic: false),
                    ["section"] = enrollment is null ? string.Empty : lookups.Section(enrollment.ClassSectionId),
                    ["method"] = payment.Method,
                    ["amount"] = ReportPaging.Money(payment.Amount),
                    ["allocated"] = ReportPaging.Money(paid),
                    ["unallocated"] = ReportPaging.Money(payment.Amount - paid)
                };
            })
            .ToList();

        return Build(rows, request);
    }

    private static ReportTableDto Build(List<Dictionary<string, string?>> rows, FeeCollectionReportQuery request)
    {
        var window = $"{request.From.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)} → {request.To.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}";

        return new ReportTableDto(
            "fee-collection",
            "Fee collection",
            "تحصيل الرسوم",
            window,
            window,
            [
                new ReportColumn("reference", "Reference", "المرجع"),
                new ReportColumn("receivedDate", "Received", "تاريخ الاستلام"),
                new ReportColumn("studentNumber", "Student number", "رقم الطالب"),
                new ReportColumn("nameEn", "Name (English)", "الاسم (إنجليزي)"),
                new ReportColumn("nameAr", "Name (Arabic)", "الاسم (عربي)"),
                new ReportColumn("gradeEn", "Grade", "الصف"),
                new ReportColumn("section", "Section", "الشعبة"),
                new ReportColumn("method", "Method", "الطريقة"),
                new ReportColumn("amount", "Amount", "المبلغ", Numeric: true),
                new ReportColumn("allocated", "Allocated", "المخصص", Numeric: true),
                new ReportColumn("unallocated", "Unallocated", "غير مخصص", Numeric: true)
            ],
            ReportPaging.Page(rows, new ReportQuery(request.Page, request.PageSize)));
    }
}

public sealed record OutstandingBalancesReportQuery(
    Guid AcademicYearId,
    Guid? GradeLevelId,
    Guid? SectionId,
    bool OnlyOutstanding,
    int Page = 1,
    int PageSize = 50) : IRequest<ReportTableDto>;

/// <summary>
/// Outstanding balances (brief §K): per student, net charged − paid, with the invoice count
/// behind it. Void invoices are excluded from every total; negative lines (discounts) are part
/// of the invoice net total, so the sum of lines is already the amount owed.
/// </summary>
public sealed class OutstandingBalancesReportHandler(IAppDbContext db)
    : IRequestHandler<OutstandingBalancesReportQuery, ReportTableDto>
{
    public async Task<ReportTableDto> Handle(OutstandingBalancesReportQuery request, CancellationToken cancellationToken)
    {
        var lookups = await ReportLookups.LoadAsync(db, cancellationToken);

        var enrollments = db.Enrollments.AsNoTracking()
            .Where(enrollment => enrollment.AcademicYearId == request.AcademicYearId
                && enrollment.Status == EnrollmentStatus.Enrolled);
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
        var invoices = await db.StudentInvoices.AsNoTracking()
            .Where(invoice => studentIds.Contains(invoice.StudentId)
                && invoice.AcademicYearId == request.AcademicYearId
                && invoice.Status != InvoiceStatus.Void)
            .Select(invoice => new { invoice.Id, invoice.StudentId })
            .ToListAsync(cancellationToken);

        var invoiceIds = invoices.Select(invoice => invoice.Id).ToList();
        var totals = await db.InvoiceLines.AsNoTracking()
            .Where(line => invoiceIds.Contains(line.StudentInvoiceId))
            .GroupBy(line => line.StudentInvoiceId)
            .Select(group => new { InvoiceId = group.Key, Amount = group.Sum(line => line.Amount) })
            .ToDictionaryAsync(row => row.InvoiceId, row => row.Amount, cancellationToken);

        var paid = await (
            from allocation in db.PaymentAllocations.AsNoTracking()
            join payment in db.Payments.AsNoTracking() on allocation.PaymentId equals payment.Id
            where invoiceIds.Contains(allocation.StudentInvoiceId) && payment.Status == PaymentStatus.Posted
            group allocation by allocation.StudentInvoiceId
            into grouped
            select new { InvoiceId = grouped.Key, Amount = grouped.Sum(row => row.Amount) })
            .ToDictionaryAsync(row => row.InvoiceId, row => row.Amount, cancellationToken);

        var rows = new List<Dictionary<string, string?>>();
        foreach (var student in scope)
        {
            var mine = invoices.Where(invoice => invoice.StudentId == student.StudentId).ToList();
            var charged = mine.Sum(invoice => totals.GetValueOrDefault(invoice.Id));
            var collected = mine.Sum(invoice => paid.GetValueOrDefault(invoice.Id));
            var balance = charged - collected;

            if (request.OnlyOutstanding && balance <= 0)
            {
                continue;
            }

            rows.Add(new Dictionary<string, string?>
            {
                ["studentNumber"] = student.StudentNumber,
                ["nameEn"] = $"{student.FirstNameEn} {student.LastNameEn}".Trim(),
                ["nameAr"] = $"{student.FirstNameAr} {student.LastNameAr}".Trim(),
                ["gradeEn"] = lookups.Grade(student.GradeLevelId, arabic: false),
                ["section"] = lookups.Section(student.ClassSectionId),
                ["invoices"] = mine.Count.ToString(CultureInfo.InvariantCulture),
                ["charged"] = ReportPaging.Money(charged),
                ["paid"] = ReportPaging.Money(collected),
                ["balance"] = ReportPaging.Money(balance),
                ["state"] = balance > 0 ? "Outstanding" : balance < 0 ? "Credit" : "Settled"
            });
        }

        var ordered = rows
            .OrderByDescending(row => ParseMoney(row["balance"]))
            .ThenBy(row => row["studentNumber"], StringComparer.Ordinal)
            .ToList();

        return Build(ordered, request);
    }

    private static decimal ParseMoney(string? value) =>
        decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0m;

    private static ReportTableDto Build(List<Dictionary<string, string?>> rows, OutstandingBalancesReportQuery request) =>
        new(
            "outstanding-balances",
            "Outstanding balances",
            "الأرصدة المستحقة",
            null,
            null,
            [
                new ReportColumn("studentNumber", "Student number", "رقم الطالب"),
                new ReportColumn("nameEn", "Name (English)", "الاسم (إنجليزي)"),
                new ReportColumn("nameAr", "Name (Arabic)", "الاسم (عربي)"),
                new ReportColumn("gradeEn", "Grade", "الصف"),
                new ReportColumn("section", "Section", "الشعبة"),
                new ReportColumn("invoices", "Invoices", "الفواتير", Numeric: true),
                new ReportColumn("charged", "Charged", "المحتسب", Numeric: true),
                new ReportColumn("paid", "Paid", "المدفوع", Numeric: true),
                new ReportColumn("balance", "Balance", "الرصيد", Numeric: true),
                new ReportColumn("state", "State", "الحالة")
            ],
            ReportPaging.Page(rows, new ReportQuery(request.Page, request.PageSize)));
}

public sealed record TeacherWorkloadReportQuery(Guid AcademicYearId, int Page = 1, int PageSize = 50)
    : IRequest<ReportTableDto>;

/// <summary>
/// Teacher workload (brief §K): active staff with their assignment count and weekly periods,
/// matching the M4 workload endpoint so the report and the screen agree.
/// </summary>
public sealed class TeacherWorkloadReportHandler(IAppDbContext db)
    : IRequestHandler<TeacherWorkloadReportQuery, ReportTableDto>
{
    public async Task<ReportTableDto> Handle(TeacherWorkloadReportQuery request, CancellationToken cancellationToken)
    {
        var staff = await db.StaffMembers.AsNoTracking()
            .Where(member => member.Status == StaffStatus.Active)
            .OrderBy(member => member.EmployeeNumber)
            .ToListAsync(cancellationToken);

        if (staff.Count == 0)
        {
            return Build([], request);
        }

        var staffIds = staff.Select(member => member.Id).ToList();
        var assignments = await db.TeacherAssignments.AsNoTracking()
            .Where(assignment => staffIds.Contains(assignment.StaffMemberId)
                && assignment.AcademicYearId == request.AcademicYearId)
            .GroupBy(assignment => assignment.StaffMemberId)
            .Select(group => new { StaffId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(row => row.StaffId, row => row.Count, cancellationToken);

        var slots = await db.TimetableSlots.AsNoTracking()
            .Where(slot => staffIds.Contains(slot.StaffMemberId)
                && slot.AcademicYearId == request.AcademicYearId)
            .GroupBy(slot => slot.StaffMemberId)
            .Select(group => new { StaffId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(row => row.StaffId, row => row.Count, cancellationToken);

        var rows = staff.Select(member => new Dictionary<string, string?>
        {
            ["employeeNumber"] = member.EmployeeNumber,
            ["nameEn"] = $"{member.FirstNameEn} {member.LastNameEn}".Trim(),
            ["nameAr"] = $"{member.FirstNameAr} {member.LastNameAr}".Trim(),
            ["position"] = member.Position,
            ["department"] = member.Department,
            ["assignments"] = assignments.GetValueOrDefault(member.Id).ToString(CultureInfo.InvariantCulture),
            ["periods"] = slots.GetValueOrDefault(member.Id).ToString(CultureInfo.InvariantCulture)
        }).ToList();

        return Build(rows, request);
    }

    private static ReportTableDto Build(List<Dictionary<string, string?>> rows, TeacherWorkloadReportQuery request) =>
        new(
            "teacher-workload",
            "Teacher workload",
            "عبء المعلمين",
            null,
            null,
            [
                new ReportColumn("employeeNumber", "Employee number", "رقم الموظف"),
                new ReportColumn("nameEn", "Name (English)", "الاسم (إنجليزي)"),
                new ReportColumn("nameAr", "Name (Arabic)", "الاسم (عربي)"),
                new ReportColumn("position", "Position", "المسمى الوظيفي"),
                new ReportColumn("department", "Department", "القسم"),
                new ReportColumn("assignments", "Assignments", "التكليفات", Numeric: true),
                new ReportColumn("periods", "Periods / week", "الحصص أسبوعياً", Numeric: true)
            ],
            ReportPaging.Page(rows, new ReportQuery(request.Page, request.PageSize)));
}

public sealed record TransfersWithdrawalsReportQuery(
    Guid? AcademicYearId,
    DateOnly? From,
    DateOnly? To,
    string? Status,
    int Page = 1,
    int PageSize = 50) : IRequest<ReportTableDto>;

/// <summary>
/// Transfers and withdrawals (brief §K): enrollment rows that closed as Withdrawn, Transferred
/// or Graduated inside the window, with the closing date and the recorded note.
/// </summary>
public sealed class TransfersWithdrawalsReportHandler(IAppDbContext db)
    : IRequestHandler<TransfersWithdrawalsReportQuery, ReportTableDto>
{
    public async Task<ReportTableDto> Handle(TransfersWithdrawalsReportQuery request, CancellationToken cancellationToken)
    {
        var lookups = await ReportLookups.LoadAsync(db, cancellationToken);

        var query = db.Enrollments.AsNoTracking()
            .Where(enrollment => enrollment.Status == EnrollmentStatus.Withdrawn
                || enrollment.Status == EnrollmentStatus.Transferred
                || enrollment.Status == EnrollmentStatus.Graduated);

        if (request.AcademicYearId is Guid yearId)
        {
            query = query.Where(enrollment => enrollment.AcademicYearId == yearId);
        }

        if (request.From is DateOnly from)
        {
            query = query.Where(enrollment => enrollment.EndDate != null && enrollment.EndDate >= from);
        }

        if (request.To is DateOnly to)
        {
            query = query.Where(enrollment => enrollment.EndDate != null && enrollment.EndDate <= to);
        }

        if (!string.IsNullOrWhiteSpace(request.Status)
            && Enum.TryParse<EnrollmentStatus>(request.Status, out var status))
        {
            query = query.Where(enrollment => enrollment.Status == status);
        }

        var page = request.Page < 1 ? 1 : request.Page;
        var pageSize = request.PageSize is < 1 or > 200 ? 50 : request.PageSize;

        // Single join: page in the database so a long history never materializes at once.
        var total = await query.CountAsync(cancellationToken);
        var data = await (
            from enrollment in query
            join student in db.Students.AsNoTracking() on enrollment.StudentId equals student.Id
            select new
            {
                EnrollmentStatus = enrollment.Status,
                enrollment.EndDate,
                enrollment.Notes,
                enrollment.GradeLevelId,
                enrollment.ClassSectionId,
                student.StudentNumber,
                student.FirstNameEn,
                student.LastNameEn,
                student.FirstNameAr,
                student.LastNameAr
            })
            .OrderByDescending(row => row.EndDate)
            .ThenBy(row => row.StudentNumber)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        var rows = data
            .Select(row => new Dictionary<string, string?>
            {
                ["studentNumber"] = row.StudentNumber,
                ["nameEn"] = $"{row.FirstNameEn} {row.LastNameEn}".Trim(),
                ["nameAr"] = $"{row.FirstNameAr} {row.LastNameAr}".Trim(),
                ["gradeEn"] = lookups.Grade(row.GradeLevelId, arabic: false),
                ["section"] = lookups.Section(row.ClassSectionId),
                ["status"] = row.EnrollmentStatus.ToString(),
                ["endDate"] = row.EndDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["notes"] = row.Notes
            })
            .ToList();

        return Build(rows, page, pageSize, total);
    }

    private static ReportTableDto Build(List<Dictionary<string, string?>> rows, int page, int pageSize, int total) =>
        new(
            "transfers-withdrawals",
            "Transfers & withdrawals",
            "الانتقالات والانسحابات",
            null,
            null,
            [
                new ReportColumn("studentNumber", "Student number", "رقم الطالب"),
                new ReportColumn("nameEn", "Name (English)", "الاسم (إنجليزي)"),
                new ReportColumn("nameAr", "Name (Arabic)", "الاسم (عربي)"),
                new ReportColumn("gradeEn", "Grade", "الصف"),
                new ReportColumn("section", "Section", "الشعبة"),
                new ReportColumn("status", "Status", "الحالة"),
                new ReportColumn("endDate", "End date", "تاريخ النهاية"),
                new ReportColumn("notes", "Notes", "ملاحظات")
            ],
            new PagedResult<Dictionary<string, string?>>(rows, page, pageSize, total));
}
