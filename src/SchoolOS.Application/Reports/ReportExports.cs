using System.Text.Json;
using MediatR;
using Microsoft.EntityFrameworkCore;
using SchoolOS.Application.Common;

namespace SchoolOS.Application.Reports;

/// <summary>Everything an exporter needs that is not part of the table itself.</summary>
public sealed record ReportExportContext(string Locale, string SchoolName, DateTimeOffset GeneratedAt)
{
    public bool Arabic => string.Equals(Locale, "ar", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Renders a report table. Implemented in Infrastructure because XLSX generation pulls a
/// package the Application layer does not depend on; PDF is deliberately browser-native
/// (printable HTML) so Arabic shaping and RTL stay the browser's job, with no font/licence
/// surprises in the server.
/// </summary>
public interface IReportExporter
{
    byte[] ToXlsx(ReportTableDto table, ReportExportContext context);

    string ToPrintableHtml(ReportTableDto table, ReportExportContext context);
}

/// <summary>
/// Every filter any report accepts. One flat record keeps a single export endpoint honest:
/// the export runs the exact same handler as the screen, only paging through the result.
/// </summary>
public sealed record ReportFilters(
    Guid? AcademicYearId = null,
    Guid? AcademicTermId = null,
    Guid? GradeLevelId = null,
    Guid? SectionId = null,
    Guid? SubjectId = null,
    string? Status = null,
    string? Search = null,
    DateOnly? From = null,
    DateOnly? To = null,
    string? Method = null,
    bool OnlyOutstanding = false);

public static class ReportExportFormats
{
    public const string Xlsx = "xlsx";

    public const string Html = "html";

    public static bool IsSupported(string? format) =>
        string.Equals(format, Xlsx, StringComparison.OrdinalIgnoreCase)
        || string.Equals(format, Html, StringComparison.OrdinalIgnoreCase);
}

public sealed record ExportReportQuery(string Report, string Format, string Locale, ReportFilters Filters)
    : IRequest<ReportExportFile>;

public sealed record ReportExportFile(string FileName, string ContentType, byte[]? Binary, string? Text);

/// <summary>
/// Exports one report by re-running its handler page by page. Bounded twice: the report's own
/// filters and <see cref="MaxRows"/>; beyond that the caller is told to narrow the filter
/// rather than being handed a half-silent truncation.
/// </summary>
public sealed class ExportReportHandler(
    IMediator mediator,
    IAppDbContext db,
    IReportExporter exporter,
    IAuditEventWriter auditEvents)
    : IRequestHandler<ExportReportQuery, ReportExportFile>
{
    public const int MaxRows = 10_000;

    private const int ExportPageSize = 200;

    public async Task<ReportExportFile> Handle(ExportReportQuery request, CancellationToken cancellationToken)
    {
        if (!ReportExportFormats.IsSupported(request.Format))
        {
            throw new ConflictException("unsupported_export_format", "Supported export formats are xlsx and html.");
        }

        var table = await CollectAsync(request, cancellationToken);
        var school = await db.Schools.AsNoTracking()
            .FirstOrDefaultAsync(row => row.Id == Domain.Structure.School.SingletonId, cancellationToken);
        var arabic = string.Equals(request.Locale, "ar", StringComparison.OrdinalIgnoreCase);
        var schoolName = school is null
            ? "SchoolOS"
            : arabic ? school.NameAr : school.NameEn;

        var context = new ReportExportContext(
            arabic ? "ar" : "en",
            string.IsNullOrWhiteSpace(schoolName) ? "SchoolOS" : schoolName,
            DateTimeOffset.UtcNow);

        var stamp = context.GeneratedAt.ToString("yyyyMMdd");

        // Exports are permission-gated and audited (docs/security-plan.md §10); the entry
        // records what was exported and how many rows left the system, never row contents.
        await auditEvents.WriteEventAsync(
            "Export",
            "Report",
            table.Key,
            JsonSerializer.Serialize(new
            {
                format = request.Format.ToLowerInvariant(),
                locale = context.Locale,
                rows = table.Rows.Total
            }),
            cancellationToken);

        if (string.Equals(request.Format, ReportExportFormats.Xlsx, StringComparison.OrdinalIgnoreCase))
        {
            return new ReportExportFile(
                $"{table.Key}-{stamp}.xlsx",
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                exporter.ToXlsx(table, context),
                null);
        }

        return new ReportExportFile(
            $"{table.Key}-{stamp}.html",
            "text/html; charset=utf-8",
            null,
            exporter.ToPrintableHtml(table, context));
    }

    private async Task<ReportTableDto> CollectAsync(ExportReportQuery request, CancellationToken cancellationToken)
    {
        var first = await mediator.Send(BuildPageQuery(request, page: 1), cancellationToken);

        if (first.Rows.Total > MaxRows)
        {
            throw new ConflictException(
                "export_too_large",
                $"This report matches {first.Rows.Total} rows; narrow the filters to {MaxRows} or fewer to export.");
        }

        var rows = first.Rows.Items.ToList();
        var page = 1;

        while (rows.Count < first.Rows.Total)
        {
            page++;
            var next = await mediator.Send(BuildPageQuery(request, page), cancellationToken);
            if (next.Rows.Items.Count == 0)
            {
                break;
            }

            rows.AddRange(next.Rows.Items);
        }

        return first with
        {
            Rows = new PagedResult<Dictionary<string, string?>>(rows, 1, rows.Count, rows.Count)
        };
    }

    private static IRequest<ReportTableDto> BuildPageQuery(ExportReportQuery request, int page)
    {
        var filters = request.Filters;
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        switch (request.Report)
        {
            case "enrollment":
                return new EnrollmentReportQuery(
                    filters.AcademicYearId,
                    filters.GradeLevelId,
                    filters.SectionId,
                    filters.Status,
                    filters.Search,
                    page,
                    ExportPageSize);

            case "attendance":
                var from = filters.From ?? new DateOnly(today.Year, today.Month, 1);
                var to = filters.To ?? today;
                return new AttendanceReportQuery(
                    from,
                    to,
                    filters.GradeLevelId,
                    filters.SectionId,
                    filters.SubjectId,
                    page,
                    ExportPageSize);

            case "academic-performance":
                return new AcademicPerformanceReportQuery(
                    Require(filters.AcademicTermId, "academicTermId"),
                    filters.GradeLevelId,
                    filters.SectionId,
                    page,
                    ExportPageSize);

            case "class-results":
                return new ClassResultsReportQuery(
                    Require(filters.AcademicTermId, "academicTermId"),
                    filters.GradeLevelId,
                    filters.SectionId,
                    page,
                    ExportPageSize);

            case "fee-collection":
                return new FeeCollectionReportQuery(
                    Require(filters.AcademicYearId, "academicYearId"),
                    filters.From ?? new DateOnly(today.Year, today.Month, 1),
                    filters.To ?? today,
                    filters.Method,
                    page,
                    ExportPageSize);

            case "outstanding-balances":
                return new OutstandingBalancesReportQuery(
                    Require(filters.AcademicYearId, "academicYearId"),
                    filters.GradeLevelId,
                    filters.SectionId,
                    filters.OnlyOutstanding,
                    page,
                    ExportPageSize);

            case "teacher-workload":
                return new TeacherWorkloadReportQuery(
                    Require(filters.AcademicYearId, "academicYearId"),
                    page,
                    ExportPageSize);

            case "transfers-withdrawals":
                return new TransfersWithdrawalsReportQuery(
                    filters.AcademicYearId,
                    filters.From,
                    filters.To,
                    filters.Status,
                    page,
                    ExportPageSize);

            default:
                throw new ConflictException("unknown_report", $"There is no report named '{request.Report}'.");
        }
    }

    private static Guid Require(Guid? value, string name) =>
        value ?? throw new ConflictException("missing_report_filter", $"The report requires the '{name}' filter.");
}
