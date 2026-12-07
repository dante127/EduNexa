using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SchoolOS.Application.Reports;

namespace SchoolOS.Api.Controllers;

[ApiController]
[Route("api/reports")]
[Authorize]
public sealed class ReportsController(IMediator mediator) : ControllerBase
{
    [HttpGet("filters")]
    [Authorize(Policy = "perm:reports.view")]
    public async Task<IActionResult> Filters(CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new GetReportFiltersQuery(), cancellationToken));

    [HttpGet("enrollment")]
    [Authorize(Policy = "perm:reports.view")]
    public async Task<IActionResult> Enrollment(
        [FromQuery] Guid? academicYearId,
        [FromQuery] Guid? gradeLevelId,
        [FromQuery] Guid? sectionId,
        [FromQuery] string? status,
        [FromQuery] string? search,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken cancellationToken = default) =>
        Ok(await mediator.Send(
            new EnrollmentReportQuery(academicYearId, gradeLevelId, sectionId, status, search, page, pageSize),
            cancellationToken));

    [HttpGet("attendance")]
    [Authorize(Policy = "perm:reports.view")]
    public async Task<IActionResult> Attendance(
        [FromQuery] DateOnly from,
        [FromQuery] DateOnly to,
        [FromQuery] Guid? gradeLevelId,
        [FromQuery] Guid? sectionId,
        [FromQuery] Guid? subjectId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken cancellationToken = default) =>
        Ok(await mediator.Send(
            new AttendanceReportQuery(from, to, gradeLevelId, sectionId, subjectId, page, pageSize),
            cancellationToken));

    [HttpGet("academic-performance")]
    [Authorize(Policy = "perm:reports.view")]
    public async Task<IActionResult> AcademicPerformance(
        [FromQuery] Guid academicTermId,
        [FromQuery] Guid? gradeLevelId,
        [FromQuery] Guid? sectionId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken cancellationToken = default) =>
        Ok(await mediator.Send(
            new AcademicPerformanceReportQuery(academicTermId, gradeLevelId, sectionId, page, pageSize),
            cancellationToken));

    [HttpGet("class-results")]
    [Authorize(Policy = "perm:reports.view")]
    public async Task<IActionResult> ClassResults(
        [FromQuery] Guid academicTermId,
        [FromQuery] Guid? gradeLevelId,
        [FromQuery] Guid? sectionId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken cancellationToken = default) =>
        Ok(await mediator.Send(
            new ClassResultsReportQuery(academicTermId, gradeLevelId, sectionId, page, pageSize),
            cancellationToken));

    [HttpGet("fee-collection")]
    [Authorize(Policy = "perm:reports.view")]
    public async Task<IActionResult> FeeCollection(
        [FromQuery] Guid academicYearId,
        [FromQuery] DateOnly from,
        [FromQuery] DateOnly to,
        [FromQuery] string? method,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken cancellationToken = default) =>
        Ok(await mediator.Send(
            new FeeCollectionReportQuery(academicYearId, from, to, method, page, pageSize),
            cancellationToken));

    [HttpGet("outstanding-balances")]
    [Authorize(Policy = "perm:reports.view")]
    public async Task<IActionResult> OutstandingBalances(
        [FromQuery] Guid academicYearId,
        [FromQuery] Guid? gradeLevelId,
        [FromQuery] Guid? sectionId,
        [FromQuery] bool onlyOutstanding = false,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken cancellationToken = default) =>
        Ok(await mediator.Send(
            new OutstandingBalancesReportQuery(
                academicYearId,
                gradeLevelId,
                sectionId,
                onlyOutstanding,
                page,
                pageSize),
            cancellationToken));

    [HttpGet("teacher-workload")]
    [Authorize(Policy = "perm:reports.view")]
    public async Task<IActionResult> TeacherWorkload(
        [FromQuery] Guid academicYearId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken cancellationToken = default) =>
        Ok(await mediator.Send(
            new TeacherWorkloadReportQuery(academicYearId, page, pageSize),
            cancellationToken));

    [HttpGet("transfers-withdrawals")]
    [Authorize(Policy = "perm:reports.view")]
    public async Task<IActionResult> TransfersWithdrawals(
        [FromQuery] Guid? academicYearId,
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        [FromQuery] string? status,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken cancellationToken = default) =>
        Ok(await mediator.Send(
            new TransfersWithdrawalsReportQuery(academicYearId, from, to, status, page, pageSize),
            cancellationToken));

    /// <summary>
    /// One export endpoint for every report: the report key selects the handler, so the file
    /// always contains exactly what the matching GET would page through.
    /// </summary>
    [HttpGet("{report}/export")]
    [Authorize(Policy = "perm:reports.view")]
    public async Task<IActionResult> Export(
        string report,
        [FromQuery] string format = ReportExportFormats.Xlsx,
        [FromQuery] string locale = "en",
        [FromQuery] Guid? academicYearId = null,
        [FromQuery] Guid? academicTermId = null,
        [FromQuery] Guid? gradeLevelId = null,
        [FromQuery] Guid? sectionId = null,
        [FromQuery] Guid? subjectId = null,
        [FromQuery] string? status = null,
        [FromQuery] string? search = null,
        [FromQuery] DateOnly? from = null,
        [FromQuery] DateOnly? to = null,
        [FromQuery] string? method = null,
        [FromQuery] bool onlyOutstanding = false,
        CancellationToken cancellationToken = default)
    {
        var file = await mediator.Send(
            new ExportReportQuery(
                report,
                format,
                locale,
                new ReportFilters(
                    academicYearId,
                    academicTermId,
                    gradeLevelId,
                    sectionId,
                    subjectId,
                    status,
                    search,
                    from,
                    to,
                    method,
                    onlyOutstanding)),
            cancellationToken);

        return file.Binary is not null
            ? File(file.Binary, file.ContentType, file.FileName)
            : Content(file.Text ?? string.Empty, file.ContentType);
    }
}

[ApiController]
[Route("api/audit")]
[Authorize(Policy = "perm:reports.view")]
public sealed class AuditController(IMediator mediator) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(
        [FromQuery] string? actor,
        [FromQuery] string? module,
        [FromQuery] string? entityType,
        [FromQuery] string? entityId,
        [FromQuery] string? action,
        [FromQuery] DateTimeOffset? from,
        [FromQuery] DateTimeOffset? to,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken cancellationToken = default) =>
        Ok(await mediator.Send(
            new ListAuditEntriesQuery(actor, module, entityType, entityId, action, from, to, page, pageSize),
            cancellationToken));

    [HttpGet("filters")]
    public async Task<IActionResult> Filters(CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new GetAuditFilterOptionsQuery(), cancellationToken));

    [HttpGet("export")]
    public async Task<IActionResult> Export(
        [FromQuery] string? actor,
        [FromQuery] string? module,
        [FromQuery] string? entityType,
        [FromQuery] string? entityId,
        [FromQuery] string? action,
        [FromQuery] DateTimeOffset? from,
        [FromQuery] DateTimeOffset? to,
        [FromQuery] string locale = "en",
        CancellationToken cancellationToken = default)
    {
        var file = await mediator.Send(
            new AuditEntryExportQuery(
                locale,
                new ListAuditEntriesQuery(actor, module, entityType, entityId, action, from, to)),
            cancellationToken);

        return File(file.Binary!, file.ContentType, file.FileName);
    }
}
