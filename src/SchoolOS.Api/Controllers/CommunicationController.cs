using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SchoolOS.Application.Communication;
using Portals = SchoolOS.Application.Portals;
using Learning = SchoolOS.Application.Learning;
using SchoolOS.Infrastructure.Identity;

namespace SchoolOS.Api.Controllers;

[ApiController]
[Route("api/announcements")]
[Authorize]
public sealed class AnnouncementsController(IMediator mediator) : ControllerBase
{
    /// <summary>Admin list — drafts included; requires the manage permission.</summary>
    [HttpGet]
    [Authorize(Policy = "perm:announcements.manage")]
    public async Task<IActionResult> List(
        [FromQuery] bool includeDrafts = true,
        CancellationToken cancellationToken = default) =>
        Ok(await mediator.Send(new ListAnnouncementsQuery(includeDrafts), cancellationToken));

    /// <summary>
    /// Portal list for parents/students. The audience is derived from the caller's role and
    /// their children's enrolments, never from a query parameter.
    /// </summary>
    [HttpGet("mine")]
    [Authorize(Roles = $"{SchoolOsRoles.Parent},{SchoolOsRoles.Student}")]
    public async Task<IActionResult> Mine(CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new ListPortalAnnouncementsQuery(), cancellationToken));

    [HttpPost]
    [Authorize(Policy = "perm:announcements.manage")]
    public async Task<IActionResult> Create(CreateAnnouncementCommand command, CancellationToken cancellationToken) =>
        Ok(await mediator.Send(command, cancellationToken));

    [HttpPost("{id:guid}/publish")]
    [Authorize(Policy = "perm:announcements.manage")]
    public async Task<IActionResult> Publish(Guid id, CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new PublishAnnouncementCommand(id), cancellationToken));
}

[ApiController]
[Route("api/notifications")]
[Authorize]
public sealed class NotificationsController(IMediator mediator) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25,
        [FromQuery] bool unreadOnly = false,
        CancellationToken cancellationToken = default) =>
        Ok(await mediator.Send(new ListMyNotificationsQuery(page, pageSize, unreadOnly), cancellationToken));

    [HttpPost("{id:guid}/read")]
    public async Task<IActionResult> MarkRead(Guid id, CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new MarkNotificationReadCommand(id), cancellationToken));

    [HttpPost("read-all")]
    public async Task<IActionResult> MarkAllRead(CancellationToken cancellationToken) =>
        Ok(new { marked = await mediator.Send(new MarkAllNotificationsReadCommand(), cancellationToken) });
}

[ApiController]
[Route("api/notification-preferences")]
[Authorize]
public sealed class NotificationPreferencesController(IMediator mediator) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new GetNotificationPreferencesQuery(), cancellationToken));

    [HttpPut]
    public async Task<IActionResult> Update(
        UpdateNotificationPreferencesCommand command,
        CancellationToken cancellationToken) =>
        Ok(await mediator.Send(command, cancellationToken));
}

[ApiController]
[Route("api/homework")]
[Authorize]
public sealed class HomeworkController(IMediator mediator) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = "perm:homework.manage")]
    public async Task<IActionResult> List(
        [FromQuery] Guid? sectionId,
        [FromQuery] Guid? subjectId,
        CancellationToken cancellationToken = default) =>
        Ok(await mediator.Send(new Portals.ListHomeworkQuery(sectionId, subjectId), cancellationToken));

    [HttpPost]
    [Authorize(Policy = "perm:homework.manage")]
    public async Task<IActionResult> Create(
        Learning.CreateHomeworkCommand command,
        CancellationToken cancellationToken) =>
        Ok(await mediator.Send(command, cancellationToken));

    [HttpPost("{id:guid}/publish")]
    [Authorize(Policy = "perm:homework.manage")]
    public async Task<IActionResult> Publish(Guid id, CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new Learning.PublishHomeworkCommand(id), cancellationToken));

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = "perm:homework.manage")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new Learning.DeleteHomeworkCommand(id), cancellationToken));

    [HttpGet("{id:guid}/submissions")]
    [Authorize(Policy = "perm:homework.manage")]
    public async Task<IActionResult> Submissions(Guid id, CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new Learning.ListHomeworkSubmissionsQuery(id), cancellationToken));

    [HttpPut("{id:guid}/submissions")]
    [Authorize(Policy = "perm:homework.manage")]
    public async Task<IActionResult> RecordSubmissions(
        Guid id,
        Learning.RecordHomeworkSubmissionsRequest request,
        CancellationToken cancellationToken) =>
        Ok(new
        {
            recorded = await mediator.Send(
                new Learning.RecordHomeworkSubmissionsCommand(id, request.Entries),
                cancellationToken)
        });
}

[ApiController]
[Route("api/outbox")]
[Authorize(Policy = "perm:announcements.manage")]
public sealed class OutboxController(IMediator mediator) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] int take = 100, CancellationToken cancellationToken = default) =>
        Ok(await mediator.Send(new ListOutboxMessagesQuery(take), cancellationToken));

    [HttpPost("dispatch")]
    public async Task<IActionResult> Dispatch(
        [FromQuery] int batchSize = 50,
        CancellationToken cancellationToken = default) =>
        Ok(await mediator.Send(new DispatchOutboxCommand(batchSize), cancellationToken));

    [HttpPost("{id:guid}/retry")]
    public async Task<IActionResult> Retry(Guid id, CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new RetryOutboxMessageCommand(id), cancellationToken));
}
