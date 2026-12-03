using MediatR;
using Microsoft.EntityFrameworkCore;
using SchoolOS.Application.Common;

namespace SchoolOS.Application.Portals;

public sealed record PortalInvoiceLineDto(string Description, decimal Amount);

public sealed record PortalInstallmentDto(int Sequence, DateOnly DueDate, decimal Amount, string Status, decimal PaidAmount);

public sealed record PortalInvoiceDto(
    Guid Id,
    string Number,
    DateOnly IssueDate,
    DateOnly DueDate,
    string Status,
    decimal Total,
    decimal PaidAmount,
    decimal Balance,
    List<PortalInvoiceLineDto> Lines,
    List<PortalInstallmentDto> Installments);

public sealed record PortalPaymentDto(
    string Reference,
    decimal Amount,
    string Method,
    DateOnly ReceivedDate,
    string Status,
    decimal UnallocatedAmount);

public sealed record PortalFinanceDto(
    Guid StudentId,
    decimal TotalCharged,
    decimal TotalDiscounts,
    decimal TotalPaid,
    decimal CreditBalance,
    decimal Balance,
    List<PortalInvoiceDto> Invoices,
    List<PortalPaymentDto> Payments);

/// <summary>
/// The child's invoices, receipts and balance. Mirrors the admin balance calculation but only
/// exposes rows belonging to the authorized student (docs/requirements.md §4.9).
/// </summary>
public sealed record GetPortalFinanceQuery(Guid StudentId) : IRequest<PortalFinanceDto>;

public sealed class GetPortalFinanceHandler(IAppDbContext db, PortalScopeResolver scope)
    : IRequestHandler<GetPortalFinanceQuery, PortalFinanceDto>
{
    public async Task<PortalFinanceDto> Handle(GetPortalFinanceQuery request, CancellationToken cancellationToken)
    {
        await scope.RequireStudentAsync(request.StudentId, cancellationToken);

        var invoices = await db.StudentInvoices.AsNoTracking()
            .Where(invoice => invoice.StudentId == request.StudentId)
            .OrderByDescending(invoice => invoice.IssueDate)
            .ToListAsync(cancellationToken);

        var invoiceIds = invoices.Select(invoice => invoice.Id).ToList();

        var lines = await db.InvoiceLines.AsNoTracking()
            .Where(line => invoiceIds.Contains(line.StudentInvoiceId))
            .ToListAsync(cancellationToken);

        var installments = await db.Installments.AsNoTracking()
            .Where(installment => invoiceIds.Contains(installment.StudentInvoiceId))
            .ToListAsync(cancellationToken);

        var payments = await db.Payments.AsNoTracking()
            .Where(payment => payment.StudentId == request.StudentId
                && payment.Status == Domain.Finance.PaymentStatus.Posted)
            .OrderByDescending(payment => payment.ReceivedDate)
            .ToListAsync(cancellationToken);

        var paymentIds = payments.Select(payment => payment.Id).ToList();
        var allocations = await db.PaymentAllocations.AsNoTracking()
            .Where(allocation => paymentIds.Contains(allocation.PaymentId))
            .ToListAsync(cancellationToken);

        var paidByInstallment = allocations
            .Where(allocation => allocation.InstallmentId is not null)
            .GroupBy(allocation => allocation.InstallmentId!.Value)
            .ToDictionary(group => group.Key, group => group.Sum(allocation => allocation.Amount));

        var paidByInvoice = allocations
            .GroupBy(allocation => allocation.StudentInvoiceId)
            .ToDictionary(group => group.Key, group => group.Sum(allocation => allocation.Amount));

        var invoiceDtos = invoices.Select(invoice =>
        {
            var invoiceLines = lines.Where(line => line.StudentInvoiceId == invoice.Id).ToList();
            var subtotal = invoiceLines.Where(line => line.Amount > 0).Sum(line => line.Amount);
            var discounts = invoiceLines.Where(line => line.Amount < 0).Sum(line => -line.Amount);
            var total = subtotal - discounts;
            var paid = paidByInvoice.GetValueOrDefault(invoice.Id);

            return new PortalInvoiceDto(
                invoice.Id,
                invoice.Number,
                invoice.IssueDate,
                invoice.DueDate,
                invoice.Status.ToString(),
                total,
                paid,
                total - paid,
                invoiceLines
                    .OrderBy(line => line.Id)
                    .Select(line => new PortalInvoiceLineDto(line.Description, line.Amount))
                    .ToList(),
                installments
                    .Where(installment => installment.StudentInvoiceId == invoice.Id)
                    .OrderBy(installment => installment.Sequence)
                    .Select(installment => new PortalInstallmentDto(
                        installment.Sequence,
                        installment.DueDate,
                        installment.Amount,
                        installment.Status.ToString(),
                        paidByInstallment.GetValueOrDefault(installment.Id)))
                    .ToList());
        }).ToList();

        // Voided invoices remain visible for transparency but never count toward the balance.
        var activeInvoiceIds = invoices
            .Where(invoice => invoice.Status != Domain.Finance.InvoiceStatus.Void)
            .Select(invoice => invoice.Id)
            .ToHashSet();

        var totalCharged = lines
            .Where(line => activeInvoiceIds.Contains(line.StudentInvoiceId) && line.Amount > 0)
            .Sum(line => line.Amount);
        var totalDiscounts = lines
            .Where(line => activeInvoiceIds.Contains(line.StudentInvoiceId) && line.Amount < 0)
            .Sum(line => -line.Amount);
        var totalPaid = allocations
            .Where(allocation => activeInvoiceIds.Contains(allocation.StudentInvoiceId))
            .Sum(allocation => allocation.Amount);

        // Anything received but not allocated to an invoice is held as credit (Q3).
        var allocatedFromPayments = allocations.Sum(allocation => allocation.Amount);
        var credit = payments.Sum(payment => payment.Amount) - allocatedFromPayments;

        var unallocatedByPayment = allocations
            .GroupBy(allocation => allocation.PaymentId)
            .ToDictionary(group => group.Key, group => group.Sum(allocation => allocation.Amount));

        return new PortalFinanceDto(
            request.StudentId,
            totalCharged,
            totalDiscounts,
            totalPaid,
            credit > 0 ? credit : 0m,
            Math.Max(0m, totalCharged - totalDiscounts - totalPaid),
            invoiceDtos,
            payments.Select(payment => new PortalPaymentDto(
                payment.Reference,
                payment.Amount,
                payment.Method,
                payment.ReceivedDate,
                payment.Status.ToString(),
                payment.Amount - unallocatedByPayment.GetValueOrDefault(payment.Id))).ToList());
    }
}
