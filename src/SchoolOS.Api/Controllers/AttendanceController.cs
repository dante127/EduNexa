using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SchoolOS.Application.Attendance;

namespace SchoolOS.Api.Controllers;

[ApiController]
[Route("api/attendance")]
[Authorize]
public sealed class AttendanceController(IMediator mediator) : ControllerBase
{
    [HttpGet("sessions")]
    [Authorize(Policy = "perm:students.view")]
    public async Task<IActionResult> ListSessions(
        [FromQuery] Guid? classSectionId,
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new ListAttendanceSessionsQuery(classSectionId, from, to), cancellationToken));

    [HttpPost("sessions")]
    [Authorize(Policy = "perm:attendance.take")]
    public async Task<IActionResult> CreateSession(
        CreateAttendanceSessionCommand command,
        CancellationToken cancellationToken) =>
        Ok(await mediator.Send(command, cancellationToken));

    [HttpGet("sessions/{sessionId:guid}/records")]
    [Authorize(Policy = "perm:students.view")]
    public async Task<IActionResult> ListRecords(Guid sessionId, CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new ListSessionRecordsQuery(sessionId), cancellationToken));

    [HttpPost("sessions/{sessionId:guid}/records")]
    [Authorize(Policy = "perm:attendance.take")]
    public async Task<IActionResult> SubmitRecords(
        Guid sessionId,
        SubmitAttendanceRequest request,
        CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new SubmitAttendanceCommand(sessionId, request.Entries), cancellationToken));

    [HttpPost("records/{recordId:guid}/correct")]
    [Authorize(Policy = "perm:attendance.correct")]
    public async Task<IActionResult> Correct(
        Guid recordId,
        CorrectAttendanceRequest request,
        CancellationToken cancellationToken) =>
        Ok(await mediator.Send(
            new CorrectAttendanceCommand(recordId, request.Status, request.MinutesLate, request.Reason),
            cancellationToken));

    [HttpGet("students/{studentId:guid}/summary")]
    [Authorize(Policy = "perm:students.view")]
    public async Task<IActionResult> StudentSummary(
        Guid studentId,
        [FromQuery] DateOnly from,
        [FromQuery] DateOnly to,
        CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new GetStudentAttendanceSummaryQuery(studentId, from, to), cancellationToken));

    [HttpPost("staff")]
    [Authorize(Policy = "perm:attendance.take")]
    public async Task<IActionResult> SubmitStaff(
        SubmitStaffAttendanceRequest request,
        CancellationToken cancellationToken) =>
        Ok(await mediator.Send(
            new SubmitStaffAttendanceCommand(request.AttendanceDate, request.Entries),
            cancellationToken));

    [HttpGet("staff")]
    [Authorize(Policy = "perm:students.view")]
    public async Task<IActionResult> ListStaff(
        [FromQuery] DateOnly from,
        [FromQuery] DateOnly to,
        CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new ListStaffAttendanceQuery(from, to), cancellationToken));
}

public sealed record SubmitAttendanceRequest(List<AttendanceEntry> Entries);

public sealed record CorrectAttendanceRequest(string Status, int? MinutesLate, string Reason);

public sealed record SubmitStaffAttendanceRequest(
    DateOnly AttendanceDate,
    List<StaffAttendanceEntryDto> Entries);
