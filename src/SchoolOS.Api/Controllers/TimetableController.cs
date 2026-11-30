using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SchoolOS.Application.Staff;

namespace SchoolOS.Api.Controllers;

[ApiController]
[Route("api/timetable")]
[Authorize]
public sealed class TimetableController(IMediator mediator) : ControllerBase
{
    [HttpGet("slots")]
    [Authorize(Policy = "perm:staff.view")]
    public async Task<IActionResult> ListSlots(
        [FromQuery] Guid? academicYearId,
        [FromQuery] Guid? academicTermId,
        [FromQuery] Guid? classSectionId,
        [FromQuery] Guid? staffMemberId,
        CancellationToken cancellationToken = default) =>
        Ok(await mediator.Send(
            new ListTimetableSlotsQuery(academicYearId, academicTermId, classSectionId, staffMemberId),
            cancellationToken));

    [HttpPost("slots")]
    [Authorize(Policy = "perm:staff.manage")]
    public async Task<IActionResult> CreateSlot(
        CreateTimetableSlotCommand command,
        CancellationToken cancellationToken) =>
        Ok(await mediator.Send(command, cancellationToken));

    [HttpDelete("slots/{id:guid}")]
    [Authorize(Policy = "perm:staff.manage")]
    public async Task<IActionResult> DeleteSlot(Guid id, CancellationToken cancellationToken)
    {
        await mediator.Send(new DeleteTimetableSlotCommand(id), cancellationToken);
        return NoContent();
    }

    [HttpGet("workload")]
    [Authorize(Policy = "perm:staff.view")]
    public async Task<IActionResult> Workload(
        [FromQuery] Guid academicYearId,
        CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new ListStaffWorkloadQuery(academicYearId), cancellationToken));
}
