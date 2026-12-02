namespace SchoolOS.Domain.Finance;

/// <summary>
/// A fee a grade level is charged per academic year (docs/database-design.md §8).
/// Amounts are positive decimals; the school currency comes from School settings (Q12).
/// </summary>
public sealed class FeeStructure
{
    public Guid Id { get; set; }

    public Guid AcademicYearId { get; set; }

    public Guid GradeLevelId { get; set; }

    /// <summary>Tuition, Registration, Transport, Books, Activity, Other.</summary>
    public string FeeType { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public decimal Amount { get; set; }

    public bool IsActive { get; set; } = true;
}

/// <summary>
/// A discount or scholarship grant approved for one student in one academic year
/// (Q3: discounts require approval; value is a percentage or fixed amount).
/// </summary>
public sealed class DiscountGrant
{
    public Guid Id { get; set; }

    public Guid StudentId { get; set; }

    public Guid AcademicYearId { get; set; }

    /// <summary>Scholarship, Sibling, StaffChild, Exemption, Other.</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>Percent or Amount.</summary>
    public string ValueType { get; set; } = "Percent";

    public decimal Value { get; set; }

    public string Reason { get; set; } = string.Empty;

    public Guid? ApprovedByUserId { get; set; }

    public DateTimeOffset? ApprovedAt { get; set; }

    public DateOnly StartsOn { get; set; }

    public DateOnly? EndsOn { get; set; }
}

/// <summary>
/// A student invoice. Posted invoices are never edited or deleted: amounts change only via
/// void + re-issue; balances are derived from lines, discounts, and allocations.
/// Number format INV-YYYY-NNNNNN from a sequence (docs/database-design.md §8).
/// </summary>
public sealed class StudentInvoice
{
    public Guid Id { get; set; }

    public Guid StudentId { get; set; }

    public Guid AcademicYearId { get; set; }

    public string Number { get; set; } = string.Empty;

    public DateOnly IssueDate { get; set; }

    public DateOnly DueDate { get; set; }

    public InvoiceStatus Status { get; set; } = InvoiceStatus.Draft;

    public string? VoidReason { get; set; }

    public Guid? VoidedByUserId { get; set; }

    public DateTimeOffset? VoidedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

public enum InvoiceStatus
{
    Draft,
    Issued,
    PartiallyPaid,
    Paid,
    Void
}

/// <summary>One charge line on an invoice; discount grants are applied as negative lines.</summary>
public sealed class InvoiceLine
{
    public Guid Id { get; set; }

    public Guid StudentInvoiceId { get; set; }

    public string Description { get; set; } = string.Empty;

    /// <summary>Positive charge, or a negative adjustment (discount/scholarship).</summary>
    public decimal Amount { get; set; }

    public Guid? DiscountGrantId { get; set; }

    public Guid? SourceFeeStructureId { get; set; }
}

/// <summary>An installment of an invoice; their amounts must sum to the invoice net total.</summary>
public sealed class Installment
{
    public Guid Id { get; set; }

    public Guid StudentInvoiceId { get; set; }

    public int Sequence { get; set; }

    public DateOnly DueDate { get; set; }

    public decimal Amount { get; set; }

    public InstallmentStatus Status { get; set; } = InstallmentStatus.Pending;
}

public enum InstallmentStatus
{
    Pending,
    PartiallyPaid,
    Paid
}

/// <summary>
/// A posted payment. Immutable once posted: corrections happen via void + a new payment,
/// or a refund; never by editing the amount (docs/database-design.md §8).
/// </summary>
public sealed class Payment
{
    public Guid Id { get; set; }

    public Guid StudentId { get; set; }

    public string Reference { get; set; } = string.Empty;

    public decimal Amount { get; set; }

    /// <summary>Cash, BankTransfer, Cheque, Card, Other.</summary>
    public string Method { get; set; } = "Cash";

    public DateOnly ReceivedDate { get; set; }

    public PaymentStatus Status { get; set; } = PaymentStatus.Posted;

    public string? VoidReason { get; set; }

    public Guid? VoidedByUserId { get; set; }

    public DateTimeOffset? VoidedAt { get; set; }

    public Guid ReceivedByUserId { get; set; }

    public string? Notes { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

public enum PaymentStatus
{
    Posted,
    Voided
}

/// <summary>
/// Allocation of a payment to an invoice (optionally a specific installment). Sum of
/// allocations per payment never exceeds the payment; per invoice never exceeds its balance.
/// </summary>
public sealed class PaymentAllocation
{
    public Guid Id { get; set; }

    public Guid PaymentId { get; set; }

    public Guid StudentInvoiceId { get; set; }

    public Guid? InstallmentId { get; set; }

    public decimal Amount { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>A refund against a posted payment; refunds are append-only, never edited.</summary>
public sealed class Refund
{
    public Guid Id { get; set; }

    public Guid PaymentId { get; set; }

    public decimal Amount { get; set; }

    public string Reason { get; set; } = string.Empty;

    /// <summary>Cash, BankTransfer, Cheque, Card, Other.</summary>
    public string Method { get; set; } = "Cash";

    public Guid ApprovedByUserId { get; set; }

    public DateTimeOffset RefundedAt { get; set; }

    public string? Notes { get; set; }
}
