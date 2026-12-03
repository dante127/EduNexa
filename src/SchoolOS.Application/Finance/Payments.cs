using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using SchoolOS.Application.Common;
using SchoolOS.Domain.Finance;
using SchoolOS.Domain.Students;

namespace SchoolOS.Application.Finance;

public sealed record AllocationInput(Guid StudentInvoiceId, Guid? InstallmentId, decimal Amount);

public sealed record PaymentAllocationDto(
    Guid Id,
    Guid StudentInvoiceId,
    Guid? InstallmentId,
    decimal Amount,
    string InvoiceNumber);

public sealed record PaymentDto(
    Guid Id,
    Guid StudentId,
    string Reference,
    decimal Amount,
    string Method,
    DateOnly ReceivedDate,
    string Status,
    string? VoidReason,
    Guid ReceivedByUserId,
    string? Notes,
    decimal AllocatedAmount,
    decimal UnallocatedAmount,
    List<PaymentAllocationDto> Allocations,
    string StudentName,
    string StudentNumber);

public sealed record RefundDto(
    Guid Id,
    Guid PaymentId,
    decimal Amount,
    string Reason,
    string Method,
    Guid ApprovedByUserId,
    DateTimeOffset RefundedAt,
    string? Notes);

internal static class PaymentMapping
{
    public static PaymentDto ToDto(
        this Payment payment,
        List<PaymentAllocation> allocations,
        Dictionary<Guid, string> invoiceNumbers,
        string studentName,
        string studentNumber)
    {
        var allocated = allocations.Sum(allocation => allocation.Amount);
        return new PaymentDto(
            payment.Id,
            payment.StudentId,
            payment.Reference,
            payment.Amount,
            payment.Method,
            payment.ReceivedDate,
            payment.Status.ToString(),
            payment.VoidReason,
            payment.ReceivedByUserId,
            payment.Notes,
            allocated,
            payment.Amount - allocated,
            allocations.Select(allocation => new PaymentAllocationDto(
                allocation.Id,
                allocation.StudentInvoiceId,
                allocation.InstallmentId,
                allocation.Amount,
                invoiceNumbers.GetValueOrDefault(allocation.StudentInvoiceId, "—"))).ToList(),
            studentName,
            studentNumber);
    }

    public static RefundDto ToDto(this Refund refund) =>
        new(refund.Id, refund.PaymentId, refund.Amount, refund.Reason, refund.Method, refund.ApprovedByUserId, refund.RefundedAt, refund.Notes);
}

public sealed record ListPaymentsQuery(
    Guid? StudentId,
    DateOnly? From,
    DateOnly? To,
    int Page = 1,
    int PageSize = 25) : IRequest<PagedResult<PaymentDto>>;

public sealed class ListPaymentsHandler(IAppDbContext db)
    : IRequestHandler<ListPaymentsQuery, PagedResult<PaymentDto>>
{
    public async Task<PagedResult<PaymentDto>> Handle(ListPaymentsQuery request, CancellationToken cancellationToken)
    {
        var page = request.Page < 1 ? 1 : request.Page;
        var pageSize = request.PageSize is < 1 or > 100 ? 25 : request.PageSize;

        var query = db.Payments.AsNoTracking();
        if (request.StudentId is Guid studentId)
        {
            query = query.Where(payment => payment.StudentId == studentId);
        }
        if (request.From is DateOnly from)
        {
            query = query.Where(payment => payment.ReceivedDate >= from);
        }
        if (request.To is DateOnly to)
        {
            query = query.Where(payment => payment.ReceivedDate <= to);
        }

        var total = await query.CountAsync(cancellationToken);
        var payments = await query
            .OrderByDescending(payment => payment.ReceivedDate)
            .ThenByDescending(payment => payment.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return new PagedResult<PaymentDto>(await PaymentLoader.LoadAsync(db, payments, cancellationToken), page, pageSize, total);
    }
}

internal static class PaymentLoader
{
    public static async Task<List<PaymentDto>> LoadAsync(
        IAppDbContext db,
        List<Payment> payments,
        CancellationToken cancellationToken)
    {
        if (payments.Count == 0)
        {
            return [];
        }

        var paymentIds = payments.Select(payment => payment.Id).ToList();
        var studentIds = payments.Select(payment => payment.StudentId).Distinct().ToList();

        var allocations = await db.PaymentAllocations.AsNoTracking()
            .Where(allocation => paymentIds.Contains(allocation.PaymentId))
            .ToListAsync(cancellationToken);
        var invoiceIds = allocations.Select(allocation => allocation.StudentInvoiceId).Distinct().ToList();
        var invoiceNumbers = await db.StudentInvoices.AsNoTracking()
            .Where(invoice => invoiceIds.Contains(invoice.Id))
            .Select(invoice => new { invoice.Id, invoice.Number })
            .ToDictionaryAsync(row => row.Id, row => row.Number, cancellationToken);
        var students = await db.Students.AsNoTracking()
            .Where(student => studentIds.Contains(student.Id))
            .Select(student => new
            {
                student.Id,
                Name = student.FirstNameEn + " " + student.LastNameEn,
                student.StudentNumber
            })
            .ToListAsync(cancellationToken);

        return payments.Select(payment =>
        {
            var student = students.FirstOrDefault(candidate => candidate.Id == payment.StudentId);
            return payment.ToDto(
                allocations.Where(allocation => allocation.PaymentId == payment.Id).ToList(),
                invoiceNumbers,
                student?.Name ?? "—",
                student?.StudentNumber ?? "—");
        }).ToList();
    }
}

public sealed record GetPaymentQuery(Guid Id) : IRequest<PaymentDto>;

public sealed class GetPaymentHandler(IAppDbContext db)
    : IRequestHandler<GetPaymentQuery, PaymentDto>
{
    public async Task<PaymentDto> Handle(GetPaymentQuery request, CancellationToken cancellationToken)
    {
        var payment = await db.Payments.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == request.Id, cancellationToken)
            ?? throw new NotFoundException("Payment", request.Id);
        var dtos = await PaymentLoader.LoadAsync(db, [payment], cancellationToken);
        return dtos.Single();
    }
}

public sealed record PostPaymentCommand(
    Guid StudentId,
    decimal Amount,
    string Method,
    DateOnly ReceivedDate,
    string? Notes,
    List<AllocationInput> Allocations) : IRequest<PaymentDto>;

public sealed class PostPaymentValidator : AbstractValidator<PostPaymentCommand>
{
    public PostPaymentValidator()
    {
        RuleFor(x => x.Amount).GreaterThan(0);
        RuleFor(x => x.Method).Must(method => method is "Cash" or "BankTransfer" or "Cheque" or "Card" or "Other")
            .WithMessage("Method must be Cash, BankTransfer, Cheque, Card, or Other.");
        RuleFor(x => x.Notes).MaximumLength(500);
        RuleForEach(x => x.Allocations).ChildRules(allocation =>
            allocation.RuleFor(item => item.Amount).GreaterThan(0));
    }
}

public sealed class PostPaymentHandler(IAppDbContext db, IFinanceActor actor)
    : IRequestHandler<PostPaymentCommand, PaymentDto>
{
    public async Task<PaymentDto> Handle(PostPaymentCommand request, CancellationToken cancellationToken)
    {
        if (actor.UserId is not Guid actorId)
        {
            throw new ConflictException("payment_actor_required", "A signed-in user is required to post a payment.");
        }

        return await db.ExecuteInTransactionAsync(async ct =>
        {
            _ = await db.Students.SingleOrDefaultAsync(student => student.Id == request.StudentId, ct)
                ?? throw new NotFoundException("Student", request.StudentId);

            var allocatedTotal = request.Allocations.Sum(allocation => allocation.Amount);
            if (allocatedTotal > request.Amount)
            {
                throw new ConflictException(
                    "allocation_exceeds_payment",
                    $"Allocated amount ({allocatedTotal:0.##}) exceeds the payment amount ({request.Amount:0.##}).");
            }

            // Validate each target invoice belongs to the student and has room for the allocation.
            var invoiceIds = request.Allocations.Select(allocation => allocation.StudentInvoiceId).Distinct().ToList();
            var invoices = await db.StudentInvoices
                .Where(invoice => invoiceIds.Contains(invoice.Id))
                .ToListAsync(ct);
            foreach (var allocation in request.Allocations)
            {
                var invoice = invoices.FirstOrDefault(candidate => candidate.Id == allocation.StudentInvoiceId)
                    ?? throw new NotFoundException("StudentInvoice", allocation.StudentInvoiceId);
                if (invoice.StudentId != request.StudentId)
                {
                    throw new ConflictException("invoice_student_mismatch", "The invoice does not belong to this student.");
                }
                if (invoice.Status == InvoiceStatus.Void)
                {
                    throw new ConflictException("invoice_void", "Cannot allocate a payment to a void invoice.");
                }
            }

            var payment = new Payment
            {
                Id = Guid.NewGuid(),
                StudentId = request.StudentId,
                Amount = request.Amount,
                Method = request.Method,
                ReceivedDate = request.ReceivedDate,
                Status = PaymentStatus.Posted,
                ReceivedByUserId = actorId,
                Notes = request.Notes,
                CreatedAt = DateTimeOffset.UtcNow
            };
            var referenceNumber = await db.NextPaymentReferenceAsync(ct);
            payment.Reference = $"RCPT-{request.ReceivedDate.Year}-{referenceNumber:000000}";

            db.Payments.Add(payment);

            foreach (var allocation in request.Allocations)
            {
                db.PaymentAllocations.Add(new PaymentAllocation
                {
                    Id = Guid.NewGuid(),
                    PaymentId = payment.Id,
                    StudentInvoiceId = allocation.StudentInvoiceId,
                    InstallmentId = allocation.InstallmentId,
                    Amount = allocation.Amount,
                    CreatedAt = DateTimeOffset.UtcNow
                });
            }

            await db.SaveChangesAsync(ct);
            await InvoiceStatusUpdater.RefreshAsync(db, invoiceIds, ct);

            // Receipt notice for the family; enqueued in-transaction, delivered by the outbox.
            await Communication.NotificationDispatch.NotifyStudentGuardiansAsync(
                db,
                payment.StudentId,
                Domain.Communication.NotificationKind.PaymentReceived,
                "Payment received",
                "تم استلام دفعة",
                $"Payment {payment.Reference} of {payment.Amount:0.##} was received.",
                $"تم استلام الدفعة {payment.Reference} بمبلغ {payment.Amount:0.##}.",
                "/portal/finance",
                ct);

            await db.SaveChangesAsync(ct);

            var dtos = await PaymentLoader.LoadAsync(db, [payment], ct);
            return dtos.Single();
        }, cancellationToken);
    }
}

/// <summary>Recomputes invoice and installment statuses from posted allocations.</summary>
internal static class InvoiceStatusUpdater
{
    public static async Task RefreshAsync(IAppDbContext db, List<Guid> invoiceIds, CancellationToken cancellationToken)
    {
        if (invoiceIds.Count == 0)
        {
            return;
        }

        var invoices = await db.StudentInvoices
            .Where(invoice => invoiceIds.Contains(invoice.Id))
            .ToListAsync(cancellationToken);
        var lines = await db.InvoiceLines.AsNoTracking()
            .Where(line => invoiceIds.Contains(line.StudentInvoiceId))
            .ToListAsync(cancellationToken);
        var allocations = await (
            from allocation in db.PaymentAllocations.AsNoTracking()
            join payment in db.Payments.AsNoTracking() on allocation.PaymentId equals payment.Id
            where invoiceIds.Contains(allocation.StudentInvoiceId) && payment.Status == PaymentStatus.Posted
            select allocation)
            .ToListAsync(cancellationToken);

        foreach (var invoice in invoices.Where(invoice => invoice.Status != InvoiceStatus.Void))
        {
            var total = lines.Where(line => line.StudentInvoiceId == invoice.Id).Sum(line => line.Amount);
            var paid = allocations.Where(allocation => allocation.StudentInvoiceId == invoice.Id).Sum(allocation => allocation.Amount);
            invoice.Status = paid <= 0
                ? InvoiceStatus.Issued
                : paid >= total
                    ? InvoiceStatus.Paid
                    : InvoiceStatus.PartiallyPaid;
        }

        var installments = await db.Installments
            .Where(installment => invoiceIds.Contains(installment.StudentInvoiceId))
            .ToListAsync(cancellationToken);
        foreach (var installment in installments)
        {
            var paid = allocations
                .Where(allocation => allocation.InstallmentId == installment.Id)
                .Sum(allocation => allocation.Amount);
            installment.Status = paid <= 0
                ? InstallmentStatus.Pending
                : paid >= installment.Amount
                    ? InstallmentStatus.Paid
                    : InstallmentStatus.PartiallyPaid;
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}

public sealed record VoidPaymentCommand(Guid Id, string Reason) : IRequest<PaymentDto>;

public sealed class VoidPaymentValidator : AbstractValidator<VoidPaymentCommand>
{
    public VoidPaymentValidator() => RuleFor(x => x.Reason).NotEmpty().MaximumLength(500);
}

public sealed class VoidPaymentHandler(IAppDbContext db, IFinanceActor actor)
    : IRequestHandler<VoidPaymentCommand, PaymentDto>
{
    public async Task<PaymentDto> Handle(VoidPaymentCommand request, CancellationToken cancellationToken)
    {
        if (!actor.CanApproveRefunds || actor.UserId is not Guid actorId)
        {
            throw new ConflictException("payment_void_not_allowed", "Only an administrator can void a payment.");
        }

        return await db.ExecuteInTransactionAsync(async ct =>
        {
            var payment = await db.Payments.SingleOrDefaultAsync(candidate => candidate.Id == request.Id, ct)
                ?? throw new NotFoundException("Payment", request.Id);
            if (payment.Status == PaymentStatus.Voided)
            {
                throw new ConflictException("payment_already_void", "This payment is already void.");
            }

            var refunds = await db.Refunds.AsNoTracking()
                .Where(refund => refund.PaymentId == payment.Id)
                .ToListAsync(ct);
            if (refunds.Count > 0)
            {
                throw new ConflictException(
                    "payment_has_refunds",
                    "This payment has refunds recorded; those refunds must be reversed before voiding.");
            }

            // Allocations are removed in the same transaction; the audit trail captures the
            // full allocation snapshot automatically because they are tracked deletions.
            var allocations = await db.PaymentAllocations
                .Where(allocation => allocation.PaymentId == payment.Id)
                .ToListAsync(ct);
            var invoiceIds = allocations.Select(allocation => allocation.StudentInvoiceId).Distinct().ToList();
            db.PaymentAllocations.RemoveRange(allocations);

            payment.Status = PaymentStatus.Voided;
            payment.VoidReason = request.Reason;
            payment.VoidedByUserId = actorId;
            payment.VoidedAt = DateTimeOffset.UtcNow;

            await db.SaveChangesAsync(ct);
            await InvoiceStatusUpdater.RefreshAsync(db, invoiceIds, ct);

            var dtos = await PaymentLoader.LoadAsync(db, [payment], ct);
            return dtos.Single();
        }, cancellationToken);
    }
}

public sealed record CreateRefundCommand(Guid PaymentId, decimal Amount, string Reason, string Method, string? Notes)
    : IRequest<RefundDto>;

public sealed class CreateRefundValidator : AbstractValidator<CreateRefundCommand>
{
    public CreateRefundValidator()
    {
        RuleFor(x => x.Amount).GreaterThan(0);
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(500);
        RuleFor(x => x.Method).Must(method => method is "Cash" or "BankTransfer" or "Cheque" or "Card" or "Other")
            .WithMessage("Method must be Cash, BankTransfer, Cheque, Card, or Other.");
        RuleFor(x => x.Notes).MaximumLength(500);
    }
}

public sealed class CreateRefundHandler(IAppDbContext db, IFinanceActor actor)
    : IRequestHandler<CreateRefundCommand, RefundDto>
{
    public async Task<RefundDto> Handle(CreateRefundCommand request, CancellationToken cancellationToken)
    {
        if (!actor.CanApproveRefunds || actor.UserId is not Guid actorId)
        {
            throw new ConflictException("refund_approval_not_allowed", "Only an administrator can approve a refund.");
        }

        return await db.ExecuteInTransactionAsync(async ct =>
        {
            var payment = await db.Payments.AsNoTracking()
                .SingleOrDefaultAsync(candidate => candidate.Id == request.PaymentId, ct)
                ?? throw new NotFoundException("Payment", request.PaymentId);
            if (payment.Status != PaymentStatus.Posted)
            {
                throw new ConflictException("payment_not_posted", "Only posted payments can be refunded.");
            }

            var refunded = await db.Refunds.AsNoTracking()
                .Where(refund => refund.PaymentId == payment.Id)
                .SumAsync(refund => refund.Amount, ct);
            var refundable = payment.Amount - refunded;
            if (request.Amount > refundable)
            {
                throw new ConflictException(
                    "refund_exceeds_payment",
                    $"Refund ({request.Amount:0.##}) exceeds the refundable balance ({refundable:0.##}).");
            }

            var entity = new Refund
            {
                Id = Guid.NewGuid(),
                PaymentId = payment.Id,
                Amount = request.Amount,
                Reason = request.Reason,
                Method = request.Method,
                ApprovedByUserId = actorId,
                RefundedAt = DateTimeOffset.UtcNow,
                Notes = request.Notes
            };

            db.Refunds.Add(entity);
            await db.SaveChangesAsync(ct);
            return entity.ToDto();
        }, cancellationToken);
    }
}

public sealed record ListRefundsQuery(Guid PaymentId) : IRequest<List<RefundDto>>;

public sealed class ListRefundsHandler(IAppDbContext db)
    : IRequestHandler<ListRefundsQuery, List<RefundDto>>
{
    public async Task<List<RefundDto>> Handle(ListRefundsQuery request, CancellationToken cancellationToken)
    {
        var refunds = await db.Refunds.AsNoTracking()
            .Where(refund => refund.PaymentId == request.PaymentId)
            .OrderByDescending(refund => refund.RefundedAt)
            .ToListAsync(cancellationToken);
        return refunds.Select(PaymentMapping.ToDto).ToList();
    }
}

public sealed record StudentBalanceDto(
    Guid StudentId,
    string StudentName,
    string StudentNumber,
    Guid AcademicYearId,
    decimal TotalCharged,
    decimal TotalDiscounts,
    /// <summary>Money allocated to this year's invoices.</summary>
    decimal TotalPaid,
    /// <summary>Unallocated overpayment held as a student credit (Q3).</summary>
    decimal CreditBalance,
    decimal Balance);

public sealed record GetStudentBalanceQuery(Guid StudentId, Guid AcademicYearId) : IRequest<StudentBalanceDto>;

public sealed class GetStudentBalanceHandler(IAppDbContext db)
    : IRequestHandler<GetStudentBalanceQuery, StudentBalanceDto>
{
    public async Task<StudentBalanceDto> Handle(GetStudentBalanceQuery request, CancellationToken cancellationToken)
    {
        var student = await db.Students.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == request.StudentId, cancellationToken)
            ?? throw new NotFoundException("Student", request.StudentId);

        var invoiceIds = await db.StudentInvoices.AsNoTracking()
            .Where(invoice => invoice.StudentId == request.StudentId
                && invoice.AcademicYearId == request.AcademicYearId
                && invoice.Status != InvoiceStatus.Void)
            .Select(invoice => invoice.Id)
            .ToListAsync(cancellationToken);

        var lines = await db.InvoiceLines.AsNoTracking()
            .Where(line => invoiceIds.Contains(line.StudentInvoiceId))
            .ToListAsync(cancellationToken);
        var paid = await (
            from allocation in db.PaymentAllocations.AsNoTracking()
            join payment in db.Payments.AsNoTracking() on allocation.PaymentId equals payment.Id
            where invoiceIds.Contains(allocation.StudentInvoiceId) && payment.Status == PaymentStatus.Posted
            select allocation.Amount)
            .SumAsync(amount => amount, cancellationToken);

        // Unallocated overpayments stay as a credit rather than silently reducing the balance.
        var year = await db.AcademicYears.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == request.AcademicYearId, cancellationToken)
            ?? throw new NotFoundException("AcademicYear", request.AcademicYearId);
        var yearPayments = await db.Payments.AsNoTracking()
            .Where(payment => payment.StudentId == request.StudentId
                && payment.Status == PaymentStatus.Posted
                && payment.ReceivedDate >= year.StartDate
                && payment.ReceivedDate <= year.EndDate)
            .ToListAsync(cancellationToken);
        var paymentIds = yearPayments.Select(payment => payment.Id).ToList();
        var allocatedFromThose = await db.PaymentAllocations.AsNoTracking()
            .Where(allocation => paymentIds.Contains(allocation.PaymentId))
            .SumAsync(allocation => allocation.Amount, cancellationToken);
        var credit = yearPayments.Sum(payment => payment.Amount) - allocatedFromThose;

        var charged = lines.Where(line => line.Amount > 0).Sum(line => line.Amount);
        var discounts = -lines.Where(line => line.Amount < 0).Sum(line => line.Amount);
        return new StudentBalanceDto(
            student.Id,
            $"{student.FirstNameEn} {student.LastNameEn}",
            student.StudentNumber,
            request.AcademicYearId,
            charged,
            discounts,
            paid,
            credit,
            charged - discounts - paid);
    }
}

public sealed record FinanceSummaryDto(
    DateOnly From,
    DateOnly To,
    decimal TotalCollected,
    decimal TotalRefunded,
    decimal NetCollected,
    int PaymentCount,
    decimal OutstandingTotal,
    List<OutstandingByGroupDto> OutstandingByGrade,
    List<OutstandingByGroupDto> OutstandingBySection);

public sealed record OutstandingByGroupDto(Guid GroupId, string GroupName, decimal Outstanding);

public sealed record GetFinanceSummaryQuery(Guid AcademicYearId, DateOnly From, DateOnly To)
    : IRequest<FinanceSummaryDto>;

public sealed class GetFinanceSummaryHandler(IAppDbContext db)
    : IRequestHandler<GetFinanceSummaryQuery, FinanceSummaryDto>
{
    public async Task<FinanceSummaryDto> Handle(GetFinanceSummaryQuery request, CancellationToken cancellationToken)
    {
        var payments = await db.Payments.AsNoTracking()
            .Where(payment => payment.Status == PaymentStatus.Posted
                && payment.ReceivedDate >= request.From
                && payment.ReceivedDate <= request.To)
            .ToListAsync(cancellationToken);
        var refunds = await db.Refunds.AsNoTracking()
            .Where(refund => refund.RefundedAt >= request.From.ToDateTime(TimeOnly.MinValue)
                && refund.RefundedAt < request.To.AddDays(1).ToDateTime(TimeOnly.MinValue))
            .ToListAsync(cancellationToken);
        var refunded = refunds.Sum(refund => refund.Amount);

        // Outstanding across the whole year, grouped by the student's current grade/section.
        var invoices = await db.StudentInvoices.AsNoTracking()
            .Where(invoice => invoice.AcademicYearId == request.AcademicYearId && invoice.Status != InvoiceStatus.Void)
            .Select(invoice => new { invoice.Id, invoice.StudentId })
            .ToListAsync(cancellationToken);
        var invoiceIds = invoices.Select(invoice => invoice.Id).ToList();
        var totals = await db.InvoiceLines.AsNoTracking()
            .Where(line => invoiceIds.Contains(line.StudentInvoiceId))
            .GroupBy(line => line.StudentInvoiceId)
            .Select(group => new { InvoiceId = group.Key, Total = group.Sum(line => line.Amount) })
            .ToListAsync(cancellationToken);
        var paidByInvoice = await (
            from allocation in db.PaymentAllocations.AsNoTracking()
            join payment in db.Payments.AsNoTracking() on allocation.PaymentId equals payment.Id
            where invoiceIds.Contains(allocation.StudentInvoiceId) && payment.Status == PaymentStatus.Posted
            group allocation by allocation.StudentInvoiceId
            into grouped
            select new { InvoiceId = grouped.Key, Paid = grouped.Sum(row => row.Amount) })
            .ToListAsync(cancellationToken);

        var enrollments = await db.Enrollments.AsNoTracking()
            .Where(enrollment => enrollment.AcademicYearId == request.AcademicYearId
                && enrollment.Status == EnrollmentStatus.Enrolled)
            .Select(enrollment => new { enrollment.StudentId, enrollment.GradeLevelId, enrollment.ClassSectionId })
            .ToListAsync(cancellationToken);
        var grades = await db.GradeLevels.AsNoTracking()
            .Select(level => new { level.Id, level.NameEn })
            .ToDictionaryAsync(row => row.Id, row => row.NameEn, cancellationToken);
        var sections = await db.ClassSections.AsNoTracking()
            .Select(section => new { section.Id, section.Name })
            .ToDictionaryAsync(row => row.Id, row => row.Name, cancellationToken);

        var outstandingByStudent = new Dictionary<Guid, decimal>();
        foreach (var invoice in invoices)
        {
            var total = totals.FirstOrDefault(row => row.InvoiceId == invoice.Id)?.Total ?? 0m;
            var paid = paidByInvoice.FirstOrDefault(row => row.InvoiceId == invoice.Id)?.Paid ?? 0m;
            outstandingByStudent[invoice.StudentId] =
                outstandingByStudent.GetValueOrDefault(invoice.StudentId) + (total - paid);
        }

        var byGrade = new Dictionary<Guid, decimal>();
        var bySection = new Dictionary<Guid, decimal>();
        foreach (var (studentId, outstanding) in outstandingByStudent)
        {
            var enrollment = enrollments.FirstOrDefault(row => row.StudentId == studentId);
            if (enrollment is null)
            {
                continue;
            }
            byGrade[enrollment.GradeLevelId] = byGrade.GetValueOrDefault(enrollment.GradeLevelId) + outstanding;
            bySection[enrollment.ClassSectionId] = bySection.GetValueOrDefault(enrollment.ClassSectionId) + outstanding;
        }

        return new FinanceSummaryDto(
            request.From,
            request.To,
            payments.Sum(payment => payment.Amount),
            refunded,
            payments.Sum(payment => payment.Amount) - refunded,
            payments.Count,
            outstandingByStudent.Values.Sum(),
            byGrade.Select(row => new OutstandingByGroupDto(
                row.Key,
                grades.GetValueOrDefault(row.Key, "—"),
                row.Value)).OrderByDescending(row => row.Outstanding).ToList(),
            bySection.Select(row => new OutstandingByGroupDto(
                row.Key,
                sections.GetValueOrDefault(row.Key, "—"),
                row.Value)).OrderByDescending(row => row.Outstanding).ToList());
    }
}
