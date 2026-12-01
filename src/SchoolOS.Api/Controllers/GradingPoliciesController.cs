using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SchoolOS.Application.Academics;

namespace SchoolOS.Api.Controllers;

[ApiController]
[Route("api/grading-policies")]
[Authorize]
public sealed class GradingPoliciesController(IMediator mediator) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = "perm:structure.view")]
    public async Task<IActionResult> List(CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new ListGradingPoliciesQuery(), cancellationToken));

    [HttpGet("{id:guid}")]
    [Authorize(Policy = "perm:structure.view")]
    public async Task<IActionResult> GetById(Guid id, CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new GetGradingPolicyQuery(id), cancellationToken));

    [HttpPost]
    [Authorize(Policy = "perm:structure.manage")]
    public async Task<IActionResult> Create(CreateGradingPolicyCommand command, CancellationToken cancellationToken) =>
        Ok(await mediator.Send(command, cancellationToken));

    [HttpPut("{id:guid}")]
    [Authorize(Policy = "perm:structure.manage")]
    public async Task<IActionResult> Update(Guid id, UpdateGradingPolicyCommand command, CancellationToken cancellationToken)
    {
        if (id != command.Id)
            return BadRequest();
        return Ok(await mediator.Send(command, cancellationToken));
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = "perm:structure.manage")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        await mediator.Send(new DeleteGradingPolicyCommand(id), cancellationToken);
        return NoContent();
    }
}
