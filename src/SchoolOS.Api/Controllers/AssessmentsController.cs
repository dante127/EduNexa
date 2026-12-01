using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SchoolOS.Application.Academics;

namespace SchoolOS.Api.Controllers;

[ApiController]
[Route("api/assessments")]
[Authorize]
public sealed class AssessmentsController(IMediator mediator) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = "perm:students.view")]
    public async Task<IActionResult> List(
        [FromQuery] Guid? classSectionId,
        [FromQuery] Guid? subjectId,
        [FromQuery] Guid? academicTermId,
        CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new ListAssessmentsQuery(classSectionId, subjectId, academicTermId), cancellationToken));

    [HttpGet("{id:guid}")]
    [Authorize(Policy = "perm:students.view")]
    public async Task<IActionResult> GetById(Guid id, CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new GetAssessmentQuery(id), cancellationToken));

    [HttpPost]
    [Authorize(Policy = "perm:grades.enter")]
    public async Task<IActionResult> Create(CreateAssessmentCommand command, CancellationToken cancellationToken) =>
        Ok(await mediator.Send(command, cancellationToken));

    [HttpPut("{id:guid}")]
    [Authorize(Policy = "perm:grades.enter")]
    public async Task<IActionResult> Update(Guid id, UpdateAssessmentCommand command, CancellationToken cancellationToken)
    {
        if (id != command.Id)
            return BadRequest();
        return Ok(await mediator.Send(command, cancellationToken));
    }

    [HttpPost("{id:guid}/submit")]
    [Authorize(Policy = "perm:grades.enter")]
    public async Task<IActionResult> Submit(Guid id, CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new SubmitAssessmentCommand(id), cancellationToken));

    [HttpPost("{id:guid}/approve")]
    [Authorize(Policy = "perm:grades.approve")]
    public async Task<IActionResult> Approve(Guid id, CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new ApproveAssessmentCommand(id), cancellationToken));

    [HttpPost("{id:guid}/publish")]
    [Authorize(Policy = "perm:grades.publish")]
    public async Task<IActionResult> Publish(Guid id, CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new PublishAssessmentCommand(id), cancellationToken));
}
