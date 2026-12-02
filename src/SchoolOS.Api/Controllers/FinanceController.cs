using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SchoolOS.Application.Finance;

namespace SchoolOS.Api.Controllers;

[ApiController]
[Route("api/invoices")]
[Authorize]
public sealed class InvoicesController(IMediator mediator) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = "perm:students.view")]
    public async Task<IActionResult> List(
        [FromQuery] Guid? studentId,
        [FromQuery] string? status,
        [FromQuery] Guid? academicYearId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25,
        CancellationToken cancellationToken = default) =>
        Ok(await mediator.Send(new ListInvoicesQuery(studentId, status, academicYearId, page, pageSize), cancellationToken));

    [HttpGet("{id:guid}")]
    [Authorize(Policy = "perm:students.view")]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new GetInvoiceQuery(id), cancellationToken));

    [HttpPost("generate")]
    [Authorize(Policy = "perm:finance.invoices.manage")]
    public async Task<IActionResult> Generate(GenerateInvoicesCommand command, CancellationToken cancellationToken) =>
        Ok(await mediator.Send(command, cancellationToken));

    [HttpPost("{id:guid}/void")]
    [Authorize(Policy = "perm:finance.refunds.approve")]
    public async Task<IActionResult> Void(Guid id, VoidInvoiceRequest request, CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new VoidInvoiceCommand(id, request.Reason), cancellationToken));
}

public sealed record VoidInvoiceRequest(string Reason);

[ApiController]
[Route("api/payments")]
[Authorize]
public sealed class PaymentsController(IMediator mediator) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = "perm:students.view")]
    public async Task<IActionResult> List(
        [FromQuery] Guid? studentId,
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25,
        CancellationToken cancellationToken = default) =>
        Ok(await mediator.Send(new ListPaymentsQuery(studentId, from, to, page, pageSize), cancellationToken));

    [HttpGet("{id:guid}")]
    [Authorize(Policy = "perm:students.view")]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new GetPaymentQuery(id), cancellationToken));

    [HttpPost]
    [Authorize(Policy = "perm:finance.payments.post")]
    public async Task<IActionResult> Post(PostPaymentCommand command, CancellationToken cancellationToken) =>
        Ok(await mediator.Send(command, cancellationToken));

    [HttpPost("{id:guid}/void")]
    [Authorize(Policy = "perm:finance.payments.post")]
    public async Task<IActionResult> Void(Guid id, VoidPaymentRequest request, CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new VoidPaymentCommand(id, request.Reason), cancellationToken));

    [HttpPost("{id:guid}/refunds")]
    [Authorize(Policy = "perm:finance.refunds.approve")]
    public async Task<IActionResult> Refund(Guid id, CreateRefundRequest request, CancellationToken cancellationToken) =>
        Ok(await mediator.Send(
            new CreateRefundCommand(id, request.Amount, request.Reason, request.Method, request.Notes),
            cancellationToken));

    [HttpGet("{id:guid}/refunds")]
    [Authorize(Policy = "perm:students.view")]
    public async Task<IActionResult> ListRefunds(Guid id, CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new ListRefundsQuery(id), cancellationToken));
}

public sealed record VoidPaymentRequest(string Reason);

public sealed record CreateRefundRequest(decimal Amount, string Reason, string Method, string? Notes);

[ApiController]
[Route("api/finance")]
[Authorize]
public sealed class FinanceReportsController(IMediator mediator) : ControllerBase
{
    [HttpGet("students/{studentId:guid}/balance")]
    [Authorize(Policy = "perm:students.view")]
    public async Task<IActionResult> StudentBalance(
        Guid studentId,
        [FromQuery] Guid academicYearId,
        CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new GetStudentBalanceQuery(studentId, academicYearId), cancellationToken));

    [HttpGet("summary")]
    [Authorize(Policy = "perm:reports.view")]
    public async Task<IActionResult> Summary(
        [FromQuery] Guid academicYearId,
        [FromQuery] DateOnly from,
        [FromQuery] DateOnly to,
        CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new GetFinanceSummaryQuery(academicYearId, from, to), cancellationToken));
}
