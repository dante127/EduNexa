using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SchoolOS.Application.Academics;

namespace SchoolOS.Api.Controllers;

[ApiController]
[Route("api")]
[Authorize]
public sealed class GradesController(IMediator mediator) : ControllerBase
{
    [HttpGet("assessments/{assessmentId:guid}/grades")]
    [Authorize(Policy = "perm:students.view")]
    public async Task<IActionResult> List(Guid assessmentId, CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new ListAssessmentGradesQuery(assessmentId), cancellationToken));

    [HttpPost("assessments/{assessmentId:guid}/grades")]
    [Authorize(Policy = "perm:grades.enter")]
    public async Task<IActionResult> Submit(
        Guid assessmentId,
        SubmitGradesRequest request,
        CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new SubmitGradesCommand(assessmentId, request.Entries), cancellationToken));

    [HttpPost("grades/{gradeId:guid}/correct")]
    [Authorize(Policy = "perm:grades.approve")]
    public async Task<IActionResult> Correct(
        Guid gradeId,
        CorrectGradeRequest request,
        CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new CorrectGradeCommand(gradeId, request.NewScore, request.Reason), cancellationToken));

    [HttpGet("grades/{gradeId:guid}/changes")]
    [Authorize(Policy = "perm:students.view")]
    public async Task<IActionResult> Changes(Guid gradeId, CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new ListGradeChangesQuery(gradeId), cancellationToken));

    [HttpGet("terms/{termId:guid}/sections/{sectionId:guid}/results")]
    [Authorize(Policy = "perm:students.view")]
    public async Task<IActionResult> TermResults(Guid termId, Guid sectionId, CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new ListTermSubjectResultsQuery(termId, sectionId), cancellationToken));

    [HttpGet("terms/{termId:guid}/students/{studentId:guid}/report-card")]
    [Authorize(Policy = "perm:students.view")]
    public async Task<IActionResult> ReportCard(Guid termId, Guid studentId, CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new GetStudentReportCardQuery(studentId, termId), cancellationToken));
}

public sealed record SubmitGradesRequest(List<GradeEntryInput> Entries);

public sealed record CorrectGradeRequest(decimal NewScore, string Reason);
