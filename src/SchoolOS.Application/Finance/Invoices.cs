using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using SchoolOS.Application.Common;
using SchoolOS.Domain.Finance;
using SchoolOS.Domain.Students;

namespace SchoolOS.Application.Finance;

public sealed record InvoiceLineDto(
    Guid Id,
    string Description,
    decimal Amount,
    Guid? DiscountGrantId,
    Guid? SourceFeeStructureId);

public sealed record InstallmentDto(
    Guid Id,
    int Sequence,
    DateOnly DueDate,
    decimal Amount,
    string Status,
    decimal PaidAmount);

public sealed record InvoiceDto(
    Guid Id,
    Guid StudentId,
    Guid AcademicYearId,
    string Number,
    DateOnly IssueDate,
    DateOnly DueDate,
    string Status,
    decimal Subtotal,
    decimal DiscountTotal,
    decimal Total,
    decimal PaidAmount,
    decimal Balance,
    string? VoidReason,
    List<InvoiceLineDto> Lines,
    List<InstallmentDto> Installments,
    string StudentName,
    string StudentNumber);

internal static class InvoiceMapping
{
    public static InvoiceDto ToDto(
        this StudentInvoice invoice,
        List<InvoiceLine> lines,
        List<Installment> installments,
        Dictionary<Guid, decimal> paidByInstallment,
        decimal paidTotal,
        string studentName,
        string studentNumber)
    {
        var subtotal = lines.Where(line => line.Amount > 0).Sum(line => line.Amount);
        var discounts = lines.Where(line => line.Amount < 0).Sum(line => -line.Amount);
        var total = subtotal - discounts;

        return new InvoiceDto(
            invoice.Id,
            invoice.StudentId,
            invoice.AcademicYearId,
            invoice.Number,
            invoice.IssueDate,
            invoice.DueDate,
            invoice.Status.ToString(),
            subtotal,
            discounts,
            total,
            paidTotal,
            total - paidTotal,
            invoice.VoidReason,
            lines.OrderBy(line => line.Id).Select(line => new InvoiceLineDto(
                line.Id,
                line.Description,
                line.Amount,
                line.DiscountGrantId,
                line.SourceFeeStructureId)).ToList(),
            installments.OrderBy(item => item.Sequence).Select(item => new InstallmentDto(
                item.Id,
                item.Sequence,
                item.DueDate,
                item.Amount,
                item.Status.ToString(),
                paidByInstallment.GetValueOrDefault(item.Id))).ToList(),
            studentName,
            studentNumber);
    }
}

public sealed record ListInvoicesQuery(
    Guid? StudentId,
    string? Status,
    Guid? AcademicYearId,
    int Page = 1,
    int PageSize = 25) : IRequest<PagedResult<InvoiceDto>>;

public sealed class ListInvoicesHandler(IAppDbContext db)
    : IRequestHandler<ListInvoicesQuery, PagedResult<InvoiceDto>>
{
    public async Task<PagedResult<InvoiceDto>> Handle(ListInvoicesQuery request, CancellationToken cancellationToken)
    {
        var page = request.Page < 1 ? 1 : request.Page;
        var pageSize = request.PageSize is < 1 or > 100 ? 25 : request.PageSize;

        var query = db.StudentInvoices.AsNoTracking();
        if (request.StudentId is Guid studentId)
        {
            query = query.Where(invoice => invoice.StudentId == studentId);
        }
        if (request.AcademicYearId is Guid yearId)
        {
            query = query.Where(invoice => invoice.AcademicYearId == yearId);
        }
        if (!string.IsNullOrWhiteSpace(request.Status)
            && Enum.TryParse<InvoiceStatus>(request.Status, ignoreCase: true, out var status))
        {
            query = query.Where(invoice => invoice.Status == status);
        }

        var total = await query.CountAsync(cancellationToken);
        var invoices = await query
            .OrderByDescending(invoice => invoice.IssueDate)
            .ThenBy(invoice => invoice.Number)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        var result = await InvoiceLoader.LoadAsync(db, invoices, cancellationToken);
        return new PagedResult<InvoiceDto>(result, page, pageSize, total);
    }
}

internal static class InvoiceLoader
{
    /// <summary>Batch-loads lines, installments, and paid amounts for the given invoices.</summary>
    public static async Task<List<InvoiceDto>> LoadAsync(
        IAppDbContext db,
        List<StudentInvoice> invoices,
        CancellationToken cancellationToken)
    {
        if (invoices.Count == 0)
        {
            return [];
        }

        var invoiceIds = invoices.Select(invoice => invoice.Id).ToList();
        var studentIds = invoices.Select(invoice => invoice.StudentId).Distinct().ToList();

        var lines = await db.InvoiceLines.AsNoTracking()
            .Where(line => invoiceIds.Contains(line.StudentInvoiceId))
            .ToListAsync(cancellationToken);
        var installments = await db.Installments.AsNoTracking()
            .Where(item => invoiceIds.Contains(item.StudentInvoiceId))
            .ToListAsync(cancellationToken);
        var students = await db.Students.AsNoTracking()
            .Where(student => studentIds.Contains(student.Id))
            .Select(student => new
            {
                student.Id,
                Name = student.FirstNameEn + " " + student.LastNameEn,
                student.StudentNumber
            })
            .ToListAsync(cancellationToken);

        // Paid amounts come only from non-voided payments.
        var allocations = await (
            from allocation in db.PaymentAllocations.AsNoTracking()
            join payment in db.Payments.AsNoTracking() on allocation.PaymentId equals payment.Id
            where invoiceIds.Contains(allocation.StudentInvoiceId) && payment.Status == PaymentStatus.Posted
            select new { allocation.StudentInvoiceId, allocation.InstallmentId, allocation.Amount })
            .ToListAsync(cancellationToken);

        var paidByInvoice = allocations
            .GroupBy(row => row.StudentInvoiceId)
            .ToDictionary(group => group.Key, group => group.Sum(row => row.Amount));
        var paidByInstallment = allocations
            .Where(row => row.InstallmentId is not null)
            .GroupBy(row => row.InstallmentId!.Value)
            .ToDictionary(group => group.Key, group => group.Sum(row => row.Amount));

        return invoices.Select(invoice =>
        {
            var student = students.FirstOrDefault(candidate => candidate.Id == invoice.StudentId);
            return invoice.ToDto(
                lines.Where(line => line.StudentInvoiceId == invoice.Id).ToList(),
                installments.Where(item => item.StudentInvoiceId == invoice.Id).ToList(),
                paidByInstallment,
                paidByInvoice.GetValueOrDefault(invoice.Id),
                student?.Name ?? "—",
                student?.StudentNumber ?? "—");
        }).ToList();
    }
}

public sealed record GetInvoiceQuery(Guid Id) : IRequest<InvoiceDto>;

public sealed class GetInvoiceHandler(IAppDbContext db)
    : IRequestHandler<GetInvoiceQuery, InvoiceDto>
{
    public async Task<InvoiceDto> Handle(GetInvoiceQuery request, CancellationToken cancellationToken)
    {
        var invoice = await db.StudentInvoices.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == request.Id, cancellationToken)
            ?? throw new NotFoundException("StudentInvoice", request.Id);
        var dtos = await InvoiceLoader.LoadAsync(db, [invoice], cancellationToken);
        return dtos.Single();
    }
}

public sealed record GenerateInvoicesCommand(
    Guid AcademicYearId,
    Guid GradeLevelId,
    Guid? ClassSectionId,
    DateOnly IssueDate,
    DateOnly DueDate,
    int InstallmentCount = 3,
    /// <summary>Optional single-student run (e.g. late enrolments); null invoices the whole roster.</summary>
    Guid? StudentId = null) : IRequest<List<InvoiceDto>>;

public sealed class GenerateInvoicesValidator : AbstractValidator<GenerateInvoicesCommand>
{
    public GenerateInvoicesValidator()
    {
        RuleFor(x => x.InstallmentCount).InclusiveBetween(1, 12);
        RuleFor(x => x.DueDate).GreaterThanOrEqualTo(x => x.IssueDate);
    }
}

public sealed class GenerateInvoicesHandler(IAppDbContext db)
    : IRequestHandler<GenerateInvoicesCommand, List<InvoiceDto>>
{
    public async Task<List<InvoiceDto>> Handle(GenerateInvoicesCommand request, CancellationToken cancellationToken)
    {
        return await db.ExecuteInTransactionAsync(async ct =>
        {
            var year = await db.AcademicYears.SingleOrDefaultAsync(candidate => candidate.Id == request.AcademicYearId, ct)
                ?? throw new NotFoundException("AcademicYear", request.AcademicYearId);

            var fees = await db.FeeStructures.AsNoTracking()
                .Where(fee => fee.AcademicYearId == request.AcademicYearId
                    && fee.GradeLevelId == request.GradeLevelId
                    && fee.IsActive)
                .OrderBy(fee => fee.FeeType)
                .ThenBy(fee => fee.Name)
                .ToListAsync(ct);
            if (fees.Count == 0)
            {
                throw new ConflictException("no_fee_structures", "No active fee structures are configured for this grade and year.");
            }

            // Roster = students with an open enrollment this year in the grade (optionally one section).
            var enrollmentQuery = db.Enrollments.AsNoTracking()
                .Where(enrollment => enrollment.AcademicYearId == request.AcademicYearId
                    && enrollment.GradeLevelId == request.GradeLevelId
                    && enrollment.Status == EnrollmentStatus.Enrolled);
            if (request.ClassSectionId is Guid sectionId)
            {
                enrollmentQuery = enrollmentQuery.Where(enrollment => enrollment.ClassSectionId == sectionId);
            }
            if (request.StudentId is Guid onlyStudentId)
            {
                enrollmentQuery = enrollmentQuery.Where(enrollment => enrollment.StudentId == onlyStudentId);
            }

            var studentIds = await enrollmentQuery
                .Select(enrollment => enrollment.StudentId)
                .Distinct()
                .ToListAsync(ct);
            if (studentIds.Count == 0)
            {
                throw new ConflictException("no_enrolled_students", "No actively enrolled students match this grade/section.");
            }

            // Skip students who already have a non-void invoice for this year, so a retry after a
            // partial failure cannot double-bill. Idempotent by design.
            var alreadyInvoiced = await db.StudentInvoices.AsNoTracking()
                .Where(invoice => invoice.AcademicYearId == request.AcademicYearId
                    && studentIds.Contains(invoice.StudentId)
                    && invoice.Status != InvoiceStatus.Void)
                .Select(invoice => invoice.StudentId)
                .Distinct()
                .ToListAsync(ct);
            var targets = studentIds.Except(alreadyInvoiced).ToList();
            if (targets.Count == 0)
            {
                throw new ConflictException("all_students_invoiced", "Every matching student already has an invoice for this year.");
            }

            // Approved discounts only (Q3); unapproved grants stay out of the invoice.
            var grants = await db.DiscountGrants.AsNoTracking()
                .Where(grant => grant.AcademicYearId == request.AcademicYearId
                    && studentIds.Contains(grant.StudentId)
                    && grant.ApprovedAt != null
                    && grant.StartsOn <= request.IssueDate
                    && (grant.EndsOn == null || grant.EndsOn >= request.IssueDate))
                .ToListAsync(ct);

            var grossPerStudent = fees.Sum(fee => fee.Amount);
            var created = new List<StudentInvoice>();
            foreach (var studentId in targets)
            {
                var invoice = new StudentInvoice
                {
                    Id = Guid.NewGuid(),
                    StudentId = studentId,
                    AcademicYearId = request.AcademicYearId,
                    IssueDate = request.IssueDate,
                    DueDate = request.DueDate,
                    Status = InvoiceStatus.Issued,
                    CreatedAt = DateTimeOffset.UtcNow
                };

                foreach (var fee in fees)
                {
                    db.InvoiceLines.Add(new InvoiceLine
                    {
                        Id = Guid.NewGuid(),
                        StudentInvoiceId = invoice.Id,
                        Description = fee.Name,
                        Amount = fee.Amount,
                        SourceFeeStructureId = fee.Id
                    });
                }

                foreach (var grant in grants.Where(grant => grant.StudentId == studentId))
                {
                    var amount = grant.ValueType == "Percent"
                        ? Math.Round(grossPerStudent * grant.Value / 100m, 2, MidpointRounding.AwayFromZero)
                        : grant.Value;
                    amount = Math.Min(amount, grossPerStudent);
                    if (amount <= 0)
                    {
                        continue;
                    }

                    db.InvoiceLines.Add(new InvoiceLine
                    {
                        Id = Guid.NewGuid(),
                        StudentInvoiceId = invoice.Id,
                        Description = $"Discount ({grant.Kind})",
                        Amount = -amount,
                        DiscountGrantId = grant.Id
                    });
                }

                var net = grossPerStudent - grants
                    .Where(grant => grant.StudentId == studentId)
                    .Sum(grant => grant.ValueType == "Percent"
                        ? Math.Round(grossPerStudent * grant.Value / 100m, 2, MidpointRounding.AwayFromZero)
                        : grant.Value);
                // Guardrail: net can never go negative even with stacked amount grants.
                net = Math.Max(net, 0m);

                var perInstallment = Math.Round(net / request.InstallmentCount, 2, MidpointRounding.AwayFromZero);
                var allocated = 0m;
                for (var sequence = 1; sequence <= request.InstallmentCount; sequence++)
                {
                    var amount = sequence == request.InstallmentCount
                        ? net - allocated
                        : perInstallment;
                    if (amount <= 0)
                    {
                        continue;
                    }
                    allocated += amount;
                    db.Installments.Add(new Installment
                    {
                        Id = Guid.NewGuid(),
                        StudentInvoiceId = invoice.Id,
                        Sequence = sequence,
                        DueDate = request.DueDate.AddMonths(sequence - 1),
                        Amount = amount,
                        Status = InstallmentStatus.Pending
                    });
                }

                // Allocate the number before insert: the unique index on number means a
                // placeholder value cannot be shared by the batch. The counter upsert takes a
                // short row lock per invoice, so concurrent generations never collide.
                var number = await db.NextInvoiceNumberAsync(year.StartDate.Year, ct);
                invoice.Number = $"INV-{year.StartDate.Year}-{number:000000}";

                db.StudentInvoices.Add(invoice);
                created.Add(invoice);
            }

            await db.SaveChangesAsync(ct);

            // Invoice-issued notices are enqueued in the same transaction (Q5); the outbox
            // dispatcher delivers them, so a mail outage never rolls back the invoice batch.
            foreach (var invoice in created)
            {
                await Communication.NotificationDispatch.NotifyStudentGuardiansAsync(
                    db,
                    invoice.StudentId,
                    Domain.Communication.NotificationKind.InvoiceIssued,
                    "New invoice issued",
                    "تم إصدار فاتورة جديدة",
                    $"Invoice {invoice.Number} is due on {invoice.DueDate:yyyy-MM-dd}.",
                    $"الفاتورة {invoice.Number} مستحقة بتاريخ {invoice.DueDate:yyyy-MM-dd}.",
                    "/portal/finance",
                    ct);
            }

            await db.SaveChangesAsync(ct);

            return await InvoiceLoader.LoadAsync(db, created, ct);
        }, cancellationToken);
    }
}

public sealed record VoidInvoiceCommand(Guid Id, string Reason) : IRequest<InvoiceDto>;

public sealed class VoidInvoiceValidator : AbstractValidator<VoidInvoiceCommand>
{
    public VoidInvoiceValidator() => RuleFor(x => x.Reason).NotEmpty().MaximumLength(500);
}

public sealed class VoidInvoiceHandler(IAppDbContext db, IFinanceActor actor)
    : IRequestHandler<VoidInvoiceCommand, InvoiceDto>
{
    public async Task<InvoiceDto> Handle(VoidInvoiceCommand request, CancellationToken cancellationToken)
    {
        if (!actor.CanApproveRefunds || actor.UserId is not Guid actorId)
        {
            throw new ConflictException("invoice_void_not_allowed", "Only an administrator can void an invoice.");
        }

        var invoice = await db.StudentInvoices.SingleOrDefaultAsync(candidate => candidate.Id == request.Id, cancellationToken)
            ?? throw new NotFoundException("StudentInvoice", request.Id);
        if (invoice.Status == InvoiceStatus.Void)
        {
            throw new ConflictException("invoice_already_void", "This invoice is already void.");
        }

        var hasPostedPayments = await db.PaymentAllocations
            .Join(db.Payments, allocation => allocation.PaymentId, payment => payment.Id, (allocation, payment) => new { allocation, payment })
            .AnyAsync(row => row.allocation.StudentInvoiceId == invoice.Id && row.payment.Status == PaymentStatus.Posted, cancellationToken);
        if (hasPostedPayments)
        {
            throw new ConflictException(
                "invoice_has_payments",
                "Payments are allocated to this invoice; refund or reallocate them before voiding.");
        }

        invoice.Status = InvoiceStatus.Void;
        invoice.VoidReason = request.Reason;
        invoice.VoidedByUserId = actorId;
        invoice.VoidedAt = DateTimeOffset.UtcNow;

        await db.SaveChangesAsync(cancellationToken);
        var dtos = await InvoiceLoader.LoadAsync(db, [invoice], cancellationToken);
        return dtos.Single();
    }
}
