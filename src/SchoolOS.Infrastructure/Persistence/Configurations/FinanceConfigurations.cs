using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SchoolOS.Domain.Finance;

namespace SchoolOS.Infrastructure.Persistence.Configurations;

public sealed class FeeStructureConfiguration : IEntityTypeConfiguration<FeeStructure>
{
    public void Configure(EntityTypeBuilder<FeeStructure> builder)
    {
        builder.ToTable("fee_structures", AppModuleSchemas.Finance, table =>
            table.HasCheckConstraint("ck_fee_structures_amount", "amount > 0"));

        builder.HasKey(fee => fee.Id);
        builder.Property(fee => fee.FeeType).HasMaxLength(30).IsRequired();
        builder.Property(fee => fee.Name).HasMaxLength(150).IsRequired();
        builder.Property(fee => fee.Amount).HasPrecision(12, 2);

        builder.HasIndex(fee => new { fee.AcademicYearId, fee.GradeLevelId, fee.Name })
            .IsUnique()
            .HasDatabaseName("ux_fee_structures");

        builder.HasOne<Domain.Structure.AcademicYear>()
            .WithMany()
            .HasForeignKey(fee => fee.AcademicYearId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Domain.Structure.GradeLevel>()
            .WithMany()
            .HasForeignKey(fee => fee.GradeLevelId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class DiscountGrantConfiguration : IEntityTypeConfiguration<DiscountGrant>
{
    public void Configure(EntityTypeBuilder<DiscountGrant> builder)
    {
        builder.ToTable("discount_grants", AppModuleSchemas.Finance, table =>
        {
            table.HasCheckConstraint("ck_discount_grants_value", "value > 0");
            table.HasCheckConstraint(
                "ck_discount_grants_percent",
                "(value_type <> 'Percent') OR (value <= 100)");
            table.HasCheckConstraint(
                "ck_discount_grants_value_type",
                "value_type IN ('Percent', 'Amount')");
            table.HasCheckConstraint(
                "ck_discount_grants_kind",
                "kind IN ('Scholarship', 'Sibling', 'StaffChild', 'Exemption', 'Other')");
        });

        builder.HasKey(grant => grant.Id);
        builder.Property(grant => grant.Kind).HasMaxLength(30).IsRequired();
        builder.Property(grant => grant.ValueType).HasMaxLength(10).IsRequired();
        builder.Property(grant => grant.Value).HasPrecision(12, 2);
        builder.Property(grant => grant.Reason).HasMaxLength(500).IsRequired();

        builder.HasIndex(grant => new { grant.StudentId, grant.AcademicYearId })
            .HasDatabaseName("ix_discounts_student_year");

        builder.HasOne<Domain.Students.Student>()
            .WithMany()
            .HasForeignKey(grant => grant.StudentId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Domain.Structure.AcademicYear>()
            .WithMany()
            .HasForeignKey(grant => grant.AcademicYearId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class StudentInvoiceConfiguration : IEntityTypeConfiguration<StudentInvoice>
{
    public void Configure(EntityTypeBuilder<StudentInvoice> builder)
    {
        builder.ToTable("student_invoices", AppModuleSchemas.Finance, table =>
        {
            table.HasCheckConstraint(
                "ck_invoices_status",
                "status IN ('Draft', 'Issued', 'PartiallyPaid', 'Paid', 'Void')");
            table.HasCheckConstraint(
                "ck_invoices_void",
                "(status <> 'Void') OR (void_reason IS NOT NULL AND voided_by_user_id IS NOT NULL AND voided_at IS NOT NULL)");
        });

        builder.HasKey(invoice => invoice.Id);
        builder.Property(invoice => invoice.Number).HasMaxLength(30).IsRequired();
        builder.Property(invoice => invoice.Status).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(invoice => invoice.VoidReason).HasMaxLength(500);
        builder.Property(invoice => invoice.CreatedAt).HasDefaultValueSql("now()");

        builder.HasIndex(invoice => invoice.Number).IsUnique().HasDatabaseName("ux_invoices_number");
        builder.HasIndex(invoice => new { invoice.StudentId, invoice.Status })
            .HasDatabaseName("ix_invoices_student_status");
        builder.HasIndex(invoice => new { invoice.Status, invoice.DueDate })
            .HasDatabaseName("ix_invoices_status_due");

        builder.HasOne<Domain.Students.Student>()
            .WithMany()
            .HasForeignKey(invoice => invoice.StudentId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Domain.Structure.AcademicYear>()
            .WithMany()
            .HasForeignKey(invoice => invoice.AcademicYearId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class InvoiceLineConfiguration : IEntityTypeConfiguration<InvoiceLine>
{
    public void Configure(EntityTypeBuilder<InvoiceLine> builder)
    {
        builder.ToTable("invoice_lines", AppModuleSchemas.Finance);

        builder.HasKey(line => line.Id);
        builder.Property(line => line.Description).HasMaxLength(300).IsRequired();
        builder.Property(line => line.Amount).HasPrecision(12, 2);

        builder.HasIndex(line => line.StudentInvoiceId).HasDatabaseName("ix_invoice_lines_invoice");

        builder.HasOne<StudentInvoice>()
            .WithMany()
            .HasForeignKey(line => line.StudentInvoiceId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<DiscountGrant>()
            .WithMany()
            .HasForeignKey(line => line.DiscountGrantId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FeeStructure>()
            .WithMany()
            .HasForeignKey(line => line.SourceFeeStructureId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class InstallmentConfiguration : IEntityTypeConfiguration<Installment>
{
    public void Configure(EntityTypeBuilder<Installment> builder)
    {
        builder.ToTable("installments", AppModuleSchemas.Finance, table =>
        {
            table.HasCheckConstraint("ck_installments_amount", "amount > 0");
            table.HasCheckConstraint(
                "ck_installments_status",
                "status IN ('Pending', 'PartiallyPaid', 'Paid')");
        });

        builder.HasKey(installment => installment.Id);
        builder.Property(installment => installment.Amount).HasPrecision(12, 2);
        builder.Property(installment => installment.Status).HasConversion<string>().HasMaxLength(20).IsRequired();

        builder.HasIndex(installment => new { installment.StudentInvoiceId, installment.Sequence })
            .IsUnique()
            .HasDatabaseName("ux_installments");

        builder.HasOne<StudentInvoice>()
            .WithMany()
            .HasForeignKey(installment => installment.StudentInvoiceId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class PaymentConfiguration : IEntityTypeConfiguration<Payment>
{
    public void Configure(EntityTypeBuilder<Payment> builder)
    {
        builder.ToTable("payments", AppModuleSchemas.Finance, table =>
        {
            table.HasCheckConstraint("ck_payments_amount", "amount > 0");
            table.HasCheckConstraint("ck_payments_status", "status IN ('Posted', 'Voided')");
            table.HasCheckConstraint(
                "ck_payments_method",
                "method IN ('Cash', 'BankTransfer', 'Cheque', 'Card', 'Other')");
            table.HasCheckConstraint(
                "ck_payments_void",
                "(status <> 'Voided') OR (void_reason IS NOT NULL AND voided_by_user_id IS NOT NULL AND voided_at IS NOT NULL)");
        });

        builder.HasKey(payment => payment.Id);
        builder.Property(payment => payment.Reference).HasMaxLength(50).IsRequired();
        builder.Property(payment => payment.Amount).HasPrecision(12, 2);
        builder.Property(payment => payment.Method).HasMaxLength(20).IsRequired();
        builder.Property(payment => payment.Status).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(payment => payment.VoidReason).HasMaxLength(500);
        builder.Property(payment => payment.Notes).HasMaxLength(500);
        builder.Property(payment => payment.CreatedAt).HasDefaultValueSql("now()");

        builder.HasIndex(payment => payment.Reference).IsUnique().HasDatabaseName("ux_payments_reference");
        builder.HasIndex(payment => new { payment.StudentId, payment.ReceivedDate })
            .HasDatabaseName("ix_payments_student_date");
        builder.HasIndex(payment => payment.ReceivedDate).HasDatabaseName("ix_payments_date");

        builder.HasOne<Domain.Students.Student>()
            .WithMany()
            .HasForeignKey(payment => payment.StudentId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class PaymentAllocationConfiguration : IEntityTypeConfiguration<PaymentAllocation>
{
    public void Configure(EntityTypeBuilder<PaymentAllocation> builder)
    {
        builder.ToTable("payment_allocations", AppModuleSchemas.Finance, table =>
            table.HasCheckConstraint("ck_allocations_amount", "amount > 0"));

        builder.HasKey(allocation => allocation.Id);
        builder.Property(allocation => allocation.Amount).HasPrecision(12, 2);
        builder.Property(allocation => allocation.CreatedAt).HasDefaultValueSql("now()");

        builder.HasIndex(allocation => new
            {
                allocation.PaymentId,
                allocation.StudentInvoiceId,
                allocation.InstallmentId
            })
            .IsUnique()
            .HasDatabaseName("ux_allocations")
            .AreNullsDistinct(false);
        builder.HasIndex(allocation => allocation.StudentInvoiceId).HasDatabaseName("ix_allocations_invoice");

        builder.HasOne<Payment>()
            .WithMany()
            .HasForeignKey(allocation => allocation.PaymentId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StudentInvoice>()
            .WithMany()
            .HasForeignKey(allocation => allocation.StudentInvoiceId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Installment>()
            .WithMany()
            .HasForeignKey(allocation => allocation.InstallmentId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class RefundConfiguration : IEntityTypeConfiguration<Refund>
{
    public void Configure(EntityTypeBuilder<Refund> builder)
    {
        builder.ToTable("refunds", AppModuleSchemas.Finance, table =>
        {
            table.HasCheckConstraint("ck_refunds_amount", "amount > 0");
            table.HasCheckConstraint(
                "ck_refunds_method",
                "method IN ('Cash', 'BankTransfer', 'Cheque', 'Card', 'Other')");
        });

        builder.HasKey(refund => refund.Id);
        builder.Property(refund => refund.Amount).HasPrecision(12, 2);
        builder.Property(refund => refund.Reason).HasMaxLength(500).IsRequired();
        builder.Property(refund => refund.Method).HasMaxLength(20).IsRequired();
        builder.Property(refund => refund.Notes).HasMaxLength(500);

        builder.HasIndex(refund => refund.PaymentId).HasDatabaseName("ix_refunds_payment");

        builder.HasOne<Payment>()
            .WithMany()
            .HasForeignKey(refund => refund.PaymentId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
