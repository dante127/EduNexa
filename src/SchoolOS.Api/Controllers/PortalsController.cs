using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SchoolOS.Application.Portals;
using SchoolOS.Infrastructure.Identity;

namespace SchoolOS.Api.Controllers;

/// <summary>
/// Parent and student portal. These endpoints carry no module permission on purpose: the
/// authorization that matters is the parent-child relationship, enforced per request inside
/// <see cref="PortalScopeResolver"/>. An out-of-scope id answers 404, never 403, so the portal
/// cannot be used to probe for other children (docs/security-plan.md §3).
/// </summary>
[ApiController]
[Route("api/portal")]
[Authorize(Roles = $"{SchoolOsRoles.Parent},{SchoolOsRoles.Student}")]
public sealed class PortalsController(IMediator mediator) : ControllerBase
{
    [HttpGet("children")]
    public async Task<IActionResult> Children(CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new ListPortalChildrenQuery(), cancellationToken));

    [HttpGet("students/{studentId:guid}/attendance")]
    public async Task<IActionResult> Attendance(
        Guid studentId,
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        CancellationToken cancellationToken)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        return Ok(await mediator.Send(
            new GetPortalAttendanceQuery(studentId, from ?? today.AddDays(-30), to ?? today),
            cancellationToken));
    }

    [HttpGet("students/{studentId:guid}/grades")]
    public async Task<IActionResult> Grades(Guid studentId, CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new ListPortalGradesQuery(studentId), cancellationToken));

    [HttpGet("students/{studentId:guid}/timetable")]
    public async Task<IActionResult> Timetable(Guid studentId, CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new GetPortalTimetableQuery(studentId), cancellationToken));

    [HttpGet("students/{studentId:guid}/homework")]
    public async Task<IActionResult> Homework(
        Guid studentId,
        [FromQuery] bool includePast = false,
        CancellationToken cancellationToken = default) =>
        Ok(await mediator.Send(new ListPortalHomeworkQuery(studentId, includePast), cancellationToken));

    [HttpGet("students/{studentId:guid}/finance")]
    public async Task<IActionResult> Finance(Guid studentId, CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new GetPortalFinanceQuery(studentId), cancellationToken));
}
