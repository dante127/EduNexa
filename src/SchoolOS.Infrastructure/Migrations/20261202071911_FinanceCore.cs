using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SchoolOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class FinanceCore : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "finance");

            // Invoice numbers are allocated by an atomic upsert counter (same pattern as
            // students.student_number_counters); payment references come from a sequence.
            migrationBuilder.Sql("""
                CREATE TABLE finance.invoice_number_counters (
                    year integer NOT NULL,
                    last_number bigint NOT NULL,
                    CONSTRAINT pk_invoice_number_counters PRIMARY KEY (year)
                );
                """);
            migrationBuilder.Sql("CREATE SEQUENCE finance.payment_reference_seq AS bigint START WITH 1 INCREMENT BY 1;");

            migrationBuilder.CreateTable(
                name: "discount_grants",
                schema: "finance",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    student_id = table.Column<Guid>(type: "uuid", nullable: false),
                    academic_year_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    value_type = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    value = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    approved_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    starts_on = table.Column<DateOnly>(type: "date", nullable: false),
                    ends_on = table.Column<DateOnly>(type: "date", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_discount_grants", x => x.id);
                    table.CheckConstraint("ck_discount_grants_kind", "kind IN ('Scholarship', 'Sibling', 'StaffChild', 'Exemption', 'Other')");
                    table.CheckConstraint("ck_discount_grants_percent", "(value_type <> 'Percent') OR (value <= 100)");
                    table.CheckConstraint("ck_discount_grants_value", "value > 0");
                    table.CheckConstraint("ck_discount_grants_value_type", "value_type IN ('Percent', 'Amount')");
                    table.ForeignKey(
                        name: "fk_discount_grants_academic_years_academic_year_id",
                        column: x => x.academic_year_id,
                        principalSchema: "structure",
                        principalTable: "academic_years",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_discount_grants_students_student_id",
                        column: x => x.student_id,
                        principalSchema: "students",
                        principalTable: "students",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "fee_structures",
                schema: "finance",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    academic_year_id = table.Column<Guid>(type: "uuid", nullable: false),
                    grade_level_id = table.Column<Guid>(type: "uuid", nullable: false),
                    fee_type = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_fee_structures", x => x.id);
                    table.CheckConstraint("ck_fee_structures_amount", "amount > 0");
                    table.ForeignKey(
                        name: "fk_fee_structures_academic_years_academic_year_id",
                        column: x => x.academic_year_id,
                        principalSchema: "structure",
                        principalTable: "academic_years",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_fee_structures_grade_levels_grade_level_id",
                        column: x => x.grade_level_id,
                        principalSchema: "structure",
                        principalTable: "grade_levels",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "payments",
                schema: "finance",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    student_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reference = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    method = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    received_date = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    void_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    voided_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    voided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    received_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_payments", x => x.id);
                    table.CheckConstraint("ck_payments_amount", "amount > 0");
                    table.CheckConstraint("ck_payments_method", "method IN ('Cash', 'BankTransfer', 'Cheque', 'Card', 'Other')");
                    table.CheckConstraint("ck_payments_status", "status IN ('Posted', 'Voided')");
                    table.CheckConstraint("ck_payments_void", "(status <> 'Voided') OR (void_reason IS NOT NULL AND voided_by_user_id IS NOT NULL AND voided_at IS NOT NULL)");
                    table.ForeignKey(
                        name: "fk_payments_students_student_id",
                        column: x => x.student_id,
                        principalSchema: "students",
                        principalTable: "students",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "student_invoices",
                schema: "finance",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    student_id = table.Column<Guid>(type: "uuid", nullable: false),
                    academic_year_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    issue_date = table.Column<DateOnly>(type: "date", nullable: false),
                    due_date = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    void_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    voided_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    voided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_student_invoices", x => x.id);
                    table.CheckConstraint("ck_invoices_status", "status IN ('Draft', 'Issued', 'PartiallyPaid', 'Paid', 'Void')");
                    table.CheckConstraint("ck_invoices_void", "(status <> 'Void') OR (void_reason IS NOT NULL AND voided_by_user_id IS NOT NULL AND voided_at IS NOT NULL)");
                    table.ForeignKey(
                        name: "fk_student_invoices_academic_years_academic_year_id",
                        column: x => x.academic_year_id,
                        principalSchema: "structure",
                        principalTable: "academic_years",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_student_invoices_students_student_id",
                        column: x => x.student_id,
                        principalSchema: "students",
                        principalTable: "students",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "refunds",
                schema: "finance",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    payment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    method = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    approved_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    refunded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_refunds", x => x.id);
                    table.CheckConstraint("ck_refunds_amount", "amount > 0");
                    table.CheckConstraint("ck_refunds_method", "method IN ('Cash', 'BankTransfer', 'Cheque', 'Card', 'Other')");
                    table.ForeignKey(
                        name: "fk_refunds_payments_payment_id",
                        column: x => x.payment_id,
                        principalSchema: "finance",
                        principalTable: "payments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "installments",
                schema: "finance",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    student_invoice_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<int>(type: "integer", nullable: false),
                    due_date = table.Column<DateOnly>(type: "date", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_installments", x => x.id);
                    table.CheckConstraint("ck_installments_amount", "amount > 0");
                    table.CheckConstraint("ck_installments_status", "status IN ('Pending', 'PartiallyPaid', 'Paid')");
                    table.ForeignKey(
                        name: "fk_installments_student_invoices_student_invoice_id",
                        column: x => x.student_invoice_id,
                        principalSchema: "finance",
                        principalTable: "student_invoices",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "invoice_lines",
                schema: "finance",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    student_invoice_id = table.Column<Guid>(type: "uuid", nullable: false),
                    description = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    discount_grant_id = table.Column<Guid>(type: "uuid", nullable: true),
                    source_fee_structure_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_invoice_lines", x => x.id);
                    table.ForeignKey(
                        name: "fk_invoice_lines_discount_grants_discount_grant_id",
                        column: x => x.discount_grant_id,
                        principalSchema: "finance",
                        principalTable: "discount_grants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_invoice_lines_fee_structures_source_fee_structure_id",
                        column: x => x.source_fee_structure_id,
                        principalSchema: "finance",
                        principalTable: "fee_structures",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_invoice_lines_student_invoices_student_invoice_id",
                        column: x => x.student_invoice_id,
                        principalSchema: "finance",
                        principalTable: "student_invoices",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "payment_allocations",
                schema: "finance",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    payment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    student_invoice_id = table.Column<Guid>(type: "uuid", nullable: false),
                    installment_id = table.Column<Guid>(type: "uuid", nullable: true),
                    amount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_payment_allocations", x => x.id);
                    table.CheckConstraint("ck_allocations_amount", "amount > 0");
                    table.ForeignKey(
                        name: "fk_payment_allocations_installments_installment_id",
                        column: x => x.installment_id,
                        principalSchema: "finance",
                        principalTable: "installments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_payment_allocations_payments_payment_id",
                        column: x => x.payment_id,
                        principalSchema: "finance",
                        principalTable: "payments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_payment_allocations_student_invoices_student_invoice_id",
                        column: x => x.student_invoice_id,
                        principalSchema: "finance",
                        principalTable: "student_invoices",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_discount_grants_academic_year_id",
                schema: "finance",
                table: "discount_grants",
                column: "academic_year_id");

            migrationBuilder.CreateIndex(
                name: "ix_discounts_student_year",
                schema: "finance",
                table: "discount_grants",
                columns: new[] { "student_id", "academic_year_id" });

            migrationBuilder.CreateIndex(
                name: "ix_fee_structures_grade_level_id",
                schema: "finance",
                table: "fee_structures",
                column: "grade_level_id");

            migrationBuilder.CreateIndex(
                name: "ux_fee_structures",
                schema: "finance",
                table: "fee_structures",
                columns: new[] { "academic_year_id", "grade_level_id", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_installments",
                schema: "finance",
                table: "installments",
                columns: new[] { "student_invoice_id", "sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_invoice_lines_discount_grant_id",
                schema: "finance",
                table: "invoice_lines",
                column: "discount_grant_id");

            migrationBuilder.CreateIndex(
                name: "ix_invoice_lines_invoice",
                schema: "finance",
                table: "invoice_lines",
                column: "student_invoice_id");

            migrationBuilder.CreateIndex(
                name: "ix_invoice_lines_source_fee_structure_id",
                schema: "finance",
                table: "invoice_lines",
                column: "source_fee_structure_id");

            migrationBuilder.CreateIndex(
                name: "ix_allocations_invoice",
                schema: "finance",
                table: "payment_allocations",
                column: "student_invoice_id");

            migrationBuilder.CreateIndex(
                name: "ix_payment_allocations_installment_id",
                schema: "finance",
                table: "payment_allocations",
                column: "installment_id");

            migrationBuilder.CreateIndex(
                name: "ux_allocations",
                schema: "finance",
                table: "payment_allocations",
                columns: new[] { "payment_id", "student_invoice_id", "installment_id" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "ix_payments_date",
                schema: "finance",
                table: "payments",
                column: "received_date");

            migrationBuilder.CreateIndex(
                name: "ix_payments_student_date",
                schema: "finance",
                table: "payments",
                columns: new[] { "student_id", "received_date" });

            migrationBuilder.CreateIndex(
                name: "ux_payments_reference",
                schema: "finance",
                table: "payments",
                column: "reference",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_refunds_payment",
                schema: "finance",
                table: "refunds",
                column: "payment_id");

            migrationBuilder.CreateIndex(
                name: "ix_invoices_status_due",
                schema: "finance",
                table: "student_invoices",
                columns: new[] { "status", "due_date" });

            migrationBuilder.CreateIndex(
                name: "ix_invoices_student_status",
                schema: "finance",
                table: "student_invoices",
                columns: new[] { "student_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_student_invoices_academic_year_id",
                schema: "finance",
                table: "student_invoices",
                column: "academic_year_id");

            migrationBuilder.CreateIndex(
                name: "ux_invoices_number",
                schema: "finance",
                table: "student_invoices",
                column: "number",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP SEQUENCE IF EXISTS finance.payment_reference_seq;");
            migrationBuilder.Sql("DROP TABLE IF EXISTS finance.invoice_number_counters;");

            migrationBuilder.DropTable(
                name: "invoice_lines",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "payment_allocations",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "refunds",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "discount_grants",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "fee_structures",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "installments",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "payments",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "student_invoices",
                schema: "finance");
        }
    }
}
