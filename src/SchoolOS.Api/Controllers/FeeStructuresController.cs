using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SchoolOS.Application.Finance;

namespace SchoolOS.Api.Controllers;

[ApiController]
[Route("api/fee-structures")]
[Authorize]
public sealed class FeeStructuresController(IMediator mediator) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = "perm:structure.view")]
    public async Task<IActionResult> List(
        [FromQuery] Guid? academicYearId,
        [FromQuery] Guid? gradeLevelId,
        CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new ListFeeStructuresQuery(academicYearId, gradeLevelId), cancellationToken));

    [HttpPost]
    [Authorize(Policy = "perm:finance.invoices.manage")]
    public async Task<IActionResult> Create(CreateFeeStructureCommand command, CancellationToken cancellationToken) =>
        Ok(await mediator.Send(command, cancellationToken));

    [HttpPut("{id:guid}")]
    [Authorize(Policy = "perm:finance.invoices.manage")]
    public async Task<IActionResult> Update(Guid id, UpdateFeeStructureCommand command, CancellationToken cancellationToken)
    {
        if (id != command.Id)
        {
            return BadRequest();
        }

        return Ok(await mediator.Send(command, cancellationToken));
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = "perm:finance.invoices.manage")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        await mediator.Send(new DeleteFeeStructureCommand(id), cancellationToken);
        return NoContent();
    }
}

[ApiController]
[Route("api/discount-grants")]
[Authorize]
public sealed class DiscountGrantsController(IMediator mediator) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = "perm:students.view")]
    public async Task<IActionResult> List(
        [FromQuery] Guid? studentId,
        [FromQuery] Guid? academicYearId,
        CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new ListDiscountGrantsQuery(studentId, academicYearId), cancellationToken));

    [HttpPost]
    [Authorize(Policy = "perm:finance.invoices.manage")]
    public async Task<IActionResult> Create(CreateDiscountGrantCommand command, CancellationToken cancellationToken) =>
        Ok(await mediator.Send(command, cancellationToken));

    [HttpPost("{id:guid}/approve")]
    [Authorize(Policy = "perm:finance.invoices.manage")]
    public async Task<IActionResult> Approve(Guid id, CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new ApproveDiscountGrantCommand(id), cancellationToken));
}
