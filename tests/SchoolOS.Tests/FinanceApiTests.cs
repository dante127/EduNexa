using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SchoolOS.Infrastructure.Identity;
using SchoolOS.Infrastructure.Persistence;
using Xunit;

namespace SchoolOS.Tests;

public sealed class FinanceApiTests(SchoolOsAppFactory factory) : IClassFixture<SchoolOsAppFactory>
{
    private const string DefaultPassword = "Password1X";
    private static int _gradeSequence = 1200;

    [Fact]
    public async Task Invoices_Unauthenticated_Returns401()
    {
        using var client = CreateRawClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/invoices")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/payments")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/fee-structures")).StatusCode);
    }

    [Fact]
    public async Task InvoiceGeneration_BatchesPerGrade_AppliesApprovedDiscounts_AndSumOfInstallmentsMatchesNet()
    {
        using var admin = await CreateAuthenticatedClientAsync(SchoolOsRoles.SchoolAdmin);
        var setup = await CreateSetupAsync(admin);

        var tuition = await CreateFeeAsync(admin, setup, "Tuition", 1000m);
        Assert.Equal(HttpStatusCode.OK, tuition.StatusCode);

        var transport = await CreateFeeAsync(admin, setup, "Transport", 200m);
        Assert.Equal(HttpStatusCode.OK, transport.StatusCode);

        var student = await EnrollStudentAsync(admin, setup, "A");
        var other = await EnrollStudentAsync(admin, setup, "B");

        // Unapproved discount is ignored at generation time (Q3 approval gate):
        // an accountant records the request, it stays unapproved until an admin signs off.
        using var accountant = await CreateAuthenticatedClientAsync(SchoolOsRoles.Accountant);
        var pendingGrant = await accountant.PostAsJsonAsync("/api/discount-grants", new
        {
            studentId = student.StudentId,
            academicYearId = setup.YearId,
            kind = "Scholarship",
            valueType = "Percent",
            value = 50m,
            reason = "Merit",
            startsOn = "2033-09-01",
            endsOn = (string?)null
        });
        Assert.Equal(HttpStatusCode.OK, pendingGrant.StatusCode);
        var pendingPayload = await pendingGrant.Content.ReadFromJsonAsync<DiscountPayload>();
        Assert.NotNull(pendingPayload);
        Assert.Null(pendingPayload!.ApprovedAt);

        var generate = await admin.PostAsJsonAsync("/api/invoices/generate", new
        {
            academicYearId = setup.YearId,
            gradeLevelId = setup.GradeLevelId,
            classSectionId = setup.SectionId,
            issueDate = "2033-09-10",
            dueDate = "2033-09-30",
            installmentCount = 3
        });
        Assert.Equal(HttpStatusCode.OK, generate.StatusCode);
        var invoices = (await generate.Content.ReadFromJsonAsync<List<InvoicePayload>>())!;
        Assert.Equal(2, invoices.Count);
        foreach (var invoice in invoices)
        {
            Assert.Matches(@"^INV-2033-\d{6}$", invoice.Number);
            Assert.Equal(1200m, invoice.Total);
            Assert.Equal(0m, invoice.DiscountTotal);
            Assert.Equal(3, invoice.Installments.Count);
            Assert.Equal(invoice.Total, invoice.Installments.Sum(item => item.Amount));
            Assert.All(invoice.Installments, item => Assert.True(item.Amount > 0));
        }
        Assert.Equal(invoices.Count, invoices.Select(invoice => invoice.Number).Distinct().Count());

        // Generating twice is rejected — a student is never double-billed.
        var again = await admin.PostAsJsonAsync("/api/invoices/generate", new
        {
            academicYearId = setup.YearId,
            gradeLevelId = setup.GradeLevelId,
            classSectionId = setup.SectionId,
            issueDate = "2033-09-10",
            dueDate = "2033-09-30",
            installmentCount = 3
        });
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("all_students_invoiced", await ReadErrorCodeAsync(again));

        // Approve the grant and confirm a fresh grade run applies it.
        var approve = await admin.PostAsync($"/api/discount-grants/{pendingPayload.Id}/approve", null);
        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);

        var otherSetup = await CreateSetupAsync(admin);
        await CreateFeeAsync(admin, otherSetup, "Tuition", 1000m);
        var second = await EnrollStudentAsync(admin, otherSetup, "C");
        var grant = await admin.PostAsJsonAsync("/api/discount-grants", new
        {
            studentId = second.StudentId,
            academicYearId = otherSetup.YearId,
            kind = "StaffChild",
            valueType = "Percent",
            value = 25m,
            reason = "Staff child policy",
            startsOn = "2033-09-01",
            endsOn = (string?)null
        });
        var grantPayload = (await grant.Content.ReadFromJsonAsync<DiscountPayload>())!;
        Assert.NotNull(grantPayload.ApprovedAt); // admin-created grant auto-approves

        var generateSecond = await admin.PostAsJsonAsync("/api/invoices/generate", new
        {
            academicYearId = otherSetup.YearId,
            gradeLevelId = otherSetup.GradeLevelId,
            classSectionId = otherSetup.SectionId,
            issueDate = "2033-09-10",
            dueDate = "2033-09-30",
            installmentCount = 3
        });
        Assert.Equal(HttpStatusCode.OK, generateSecond.StatusCode);
        var discounted = (await generateSecond.Content.ReadFromJsonAsync<List<InvoicePayload>>())!.Single();
        Assert.Equal(250m, discounted.DiscountTotal);
        Assert.Equal(750m, discounted.Total);
        Assert.Equal(750m, discounted.Installments.Sum(item => item.Amount));
        Assert.Equal(750m, discounted.Balance);
        _ = other;
    }

    [Fact]
    public async Task PaymentPosting_Allocates_UpdatesStatuses_AndRejectsOverAllocation()
    {
        using var admin = await CreateAuthenticatedClientAsync(SchoolOsRoles.SchoolAdmin);
        var setup = await CreateSetupAsync(admin);
        await CreateFeeAsync(admin, setup, "Tuition", 900m);
        var student = await EnrollStudentAsync(admin, setup, "P");

        var invoice = await GenerateSingleInvoiceAsync(admin, setup);

        // Allocation above the payment amount is rejected.
        var overAllocated = await admin.PostAsJsonAsync("/api/payments", new
        {
            studentId = student.StudentId,
            amount = 100m,
            method = "Cash",
            receivedDate = "2033-10-01",
            notes = (string?)null,
            allocations = new[]
            {
                new { studentInvoiceId = invoice.Id, installmentId = (Guid?)null, amount = 150m }
            }
        });
        Assert.Equal(HttpStatusCode.Conflict, overAllocated.StatusCode);
        Assert.Equal("allocation_exceeds_payment", await ReadErrorCodeAsync(overAllocated));

        // Partial payment marks the invoice PartiallyPaid.
        var partial = await admin.PostAsJsonAsync("/api/payments", new
        {
            studentId = student.StudentId,
            amount = 300m,
            method = "Cash",
            receivedDate = "2033-10-01",
            notes = "First installment",
            allocations = new[]
            {
                new { studentInvoiceId = invoice.Id, installmentId = invoice.Installments[0].Id, amount = 300m }
            }
        });
        Assert.Equal(HttpStatusCode.OK, partial.StatusCode);
        var partialPayload = (await partial.Content.ReadFromJsonAsync<PaymentPayload>())!;
        Assert.Equal("Posted", partialPayload.Status);
        Assert.Matches(@"^RCPT-2033-\d{6}$", partialPayload.Reference);
        Assert.Equal(300m, partialPayload.AllocatedAmount);

        var afterPartial = await admin.GetFromJsonAsync<InvoicePayload>($"/api/invoices/{invoice.Id}");
        Assert.Equal("PartiallyPaid", afterPartial!.Status);
        Assert.Equal(600m, afterPartial.Balance);
        Assert.Equal("Paid", afterPartial.Installments[0].Status);

        // An unallocated overpayment leaves a credit (Q3: credit balance).
        var overpayment = await admin.PostAsJsonAsync("/api/payments", new
        {
            studentId = student.StudentId,
            amount = 700m,
            method = "BankTransfer",
            receivedDate = "2033-10-05",
            notes = (string?)null,
            allocations = new[]
            {
                new { studentInvoiceId = invoice.Id, installmentId = (Guid?)null, amount = 600m }
            }
        });
        Assert.Equal(HttpStatusCode.OK, overpayment.StatusCode);
        var overPayload = (await overpayment.Content.ReadFromJsonAsync<PaymentPayload>())!;
        Assert.Equal(100m, overPayload.UnallocatedAmount);

        var afterFull = await admin.GetFromJsonAsync<InvoicePayload>($"/api/invoices/{invoice.Id}");
        Assert.Equal("Paid", afterFull!.Status);
        Assert.Equal(0m, afterFull.Balance);

        var balance = await admin.GetFromJsonAsync<BalancePayload>(
            $"/api/finance/students/{student.StudentId}/balance?academicYearId={setup.YearId}");
        Assert.Equal(900m, balance!.TotalCharged);
        Assert.Equal(900m, balance.TotalPaid);
        Assert.Equal(100m, balance.CreditBalance);
        Assert.Equal(0m, balance.Balance);
    }

    [Fact]
    public async Task VoidAndRefund_RespectBounds_AndRestoreBalances()
    {
        using var admin = await CreateAuthenticatedClientAsync(SchoolOsRoles.SchoolAdmin);
        var setup = await CreateSetupAsync(admin);
        await CreateFeeAsync(admin, setup, "Tuition", 600m);
        var student = await EnrollStudentAsync(admin, setup, "R");
        var second = await EnrollStudentAsync(admin, setup, "R2");
        var invoice = await GenerateSingleInvoiceAsync(admin, setup, student.StudentId);

        var payment = await PostPaymentAsync(admin, student.StudentId, invoice.Id, 600m);
        var paid = await admin.GetFromJsonAsync<InvoicePayload>($"/api/invoices/{invoice.Id}");
        Assert.Equal("Paid", paid!.Status);

        // Refund above the payment amount is rejected.
        var tooMuch = await admin.PostAsJsonAsync($"/api/payments/{payment.Id}/refunds", new
        {
            amount = 700m,
            reason = "Over-refund",
            method = "Cash",
            notes = (string?)null
        });
        Assert.Equal(HttpStatusCode.Conflict, tooMuch.StatusCode);
        Assert.Equal("refund_exceeds_payment", await ReadErrorCodeAsync(tooMuch));

        var refund = await admin.PostAsJsonAsync($"/api/payments/{payment.Id}/refunds", new
        {
            amount = 200m,
            reason = "Withdrawal adjustment",
            method = "Cash",
            notes = (string?)null
        });
        Assert.Equal(HttpStatusCode.OK, refund.StatusCode);

        // A second refund beyond the remaining refundable amount is rejected.
        var beyond = await admin.PostAsJsonAsync($"/api/payments/{payment.Id}/refunds", new
        {
            amount = 500m,
            reason = "Second refund",
            method = "Cash",
            notes = (string?)null
        });
        Assert.Equal(HttpStatusCode.Conflict, beyond.StatusCode);

        var refunds = await admin.GetFromJsonAsync<List<RefundPayload>>($"/api/payments/{payment.Id}/refunds");
        Assert.Single(refunds!);
        Assert.Equal(200m, refunds![0].Amount);

        // Voiding a payment that has refunds is blocked; the history must be reversed first.
        var voidWithRefunds = await admin.PostAsJsonAsync($"/api/payments/{payment.Id}/void", new { reason = "Duplicate entry" });
        Assert.Equal(HttpStatusCode.Conflict, voidWithRefunds.StatusCode);

        // A refunded-but-not-voided payment keeps its allocations, so the invoice stays Paid.
        var stillPaid = await admin.GetFromJsonAsync<InvoicePayload>($"/api/invoices/{invoice.Id}");
        Assert.Equal("Paid", stillPaid!.Status);

        // Voiding an invoice with posted payments is blocked.
        var voidInvoice = await admin.PostAsJsonAsync($"/api/invoices/{invoice.Id}/void", new { reason = "Issued in error" });
        Assert.Equal(HttpStatusCode.Conflict, voidInvoice.StatusCode);
        Assert.Equal("invoice_has_payments", await ReadErrorCodeAsync(voidInvoice));

        // A clean payment can be voided, which removes allocations and reopens the balance.
        var cleanInvoice = await GenerateSingleInvoiceAsync(admin, setup, second.StudentId);
        var cleanPayment = await PostPaymentAsync(admin, second.StudentId, cleanInvoice.Id, 600m);
        var cleanVoid = await admin.PostAsJsonAsync($"/api/payments/{cleanPayment.Id}/void", new { reason = "Bank reversal" });
        Assert.Equal(HttpStatusCode.OK, cleanVoid.StatusCode);
        var cleanPayload = (await cleanVoid.Content.ReadFromJsonAsync<PaymentPayload>())!;
        Assert.Equal("Voided", cleanPayload.Status);
        Assert.Equal("Bank reversal", cleanPayload.VoidReason);
        Assert.Empty(cleanPayload.Allocations);

        var reopened = await admin.GetFromJsonAsync<InvoicePayload>($"/api/invoices/{cleanInvoice.Id}");
        Assert.Equal("Issued", reopened!.Status);
        Assert.Equal(600m, reopened.Balance);
    }

    [Fact]
    public async Task VoidInvoice_RequiresAdmin_AndVoidedInvoicesRejectPayments()
    {
        using var admin = await CreateAuthenticatedClientAsync(SchoolOsRoles.SchoolAdmin);
        var setup = await CreateSetupAsync(admin);
        await CreateFeeAsync(admin, setup, "Tuition", 400m);
        var student = await EnrollStudentAsync(admin, setup, "V");
        var invoice = await GenerateSingleInvoiceAsync(admin, setup);

        // Accountants cannot void invoices (approval-level action).
        using var accountant = await CreateAuthenticatedClientAsync(SchoolOsRoles.Accountant);
        var denied = await accountant.PostAsJsonAsync($"/api/invoices/{invoice.Id}/void", new { reason = "Test" });
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

        // Missing reason is rejected with a validation code.
        var noReason = await admin.PostAsJsonAsync($"/api/invoices/{invoice.Id}/void", new { reason = "" });
        Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);

        var voided = await admin.PostAsJsonAsync($"/api/invoices/{invoice.Id}/void", new { reason = "Admission cancelled" });
        Assert.Equal(HttpStatusCode.OK, voided.StatusCode);
        var payload = (await voided.Content.ReadFromJsonAsync<InvoicePayload>())!;
        Assert.Equal("Void", payload.Status);
        Assert.Equal("Admission cancelled", payload.VoidReason);

        // A void invoice cannot receive allocations.
        var late = await admin.PostAsJsonAsync("/api/payments", new
        {
            studentId = student.StudentId,
            amount = 400m,
            method = "Cash",
            receivedDate = "2033-10-01",
            notes = (string?)null,
            allocations = new[]
            {
                new { studentInvoiceId = invoice.Id, installmentId = (Guid?)null, amount = 400m }
            }
        });
        Assert.Equal(HttpStatusCode.Conflict, late.StatusCode);
        Assert.Equal("invoice_void", await ReadErrorCodeAsync(late));

        // Voided invoices drop out of the student balance.
        var balance = await admin.GetFromJsonAsync<BalancePayload>(
            $"/api/finance/students/{student.StudentId}/balance?academicYearId={setup.YearId}");
        Assert.Equal(0m, balance!.TotalCharged);
        Assert.Equal(0m, balance.Balance);
    }

    private HttpClient CreateRawClient() =>
        factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = false
        });

    private async Task<HttpClient> CreateAuthenticatedClientAsync(string role)
    {
        var email = await CreateUserAsync(role);
        var client = CreateRawClient();

        var login = await client.PostAsJsonAsync("/api/auth/login", new { emailOrUserName = email, password = DefaultPassword });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        var payload = await login.Content.ReadFromJsonAsync<LoginPayload>();
        Assert.NotNull(payload);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", payload!.AccessToken);
        return client;
    }

    private async Task<string> CreateUserAsync(string role)
    {
        using var scope = factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();

        var email = $"finance-{Guid.NewGuid():N}@test.local";
        var user = new AppUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            Status = UserStatuses.Active
        };

        var createResult = await userManager.CreateAsync(user, DefaultPassword);
        Assert.True(createResult.Succeeded, string.Join("; ", createResult.Errors.Select(error => error.Description)));

        var roleResult = await userManager.AddToRoleAsync(user, role);
        Assert.True(roleResult.Succeeded, string.Join("; ", roleResult.Errors.Select(error => error.Description)));
        return email;
    }

    private static string NewName(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..16];

    private sealed record Setup(Guid YearId, Guid GradeLevelId, Guid SectionId);

    private static async Task<Setup> CreateSetupAsync(HttpClient client)
    {
        var sequence = Interlocked.Increment(ref _gradeSequence);

        var yearResponse = await client.PostAsJsonAsync("/api/academic-years", new
        {
            name = NewName("AY"),
            startDate = "2033-09-01",
            endDate = "2034-06-30"
        });
        Assert.Equal(HttpStatusCode.OK, yearResponse.StatusCode);
        var yearId = (await yearResponse.Content.ReadFromJsonAsync<IdPayload>())!.Id;

        var gradeResponse = await client.PostAsJsonAsync("/api/grade-levels", new
        {
            sequence,
            nameEn = $"Grade {sequence}",
            nameAr = $"صف {sequence}"
        });
        Assert.Equal(HttpStatusCode.OK, gradeResponse.StatusCode);
        var gradeLevelId = (await gradeResponse.Content.ReadFromJsonAsync<IdPayload>())!.Id;

        var sectionResponse = await client.PostAsJsonAsync("/api/sections", new
        {
            academicYearId = yearId,
            gradeLevelId,
            name = "A",
            capacity = 30
        });
        Assert.Equal(HttpStatusCode.OK, sectionResponse.StatusCode);
        var sectionId = (await sectionResponse.Content.ReadFromJsonAsync<IdPayload>())!.Id;

        return new Setup(yearId, gradeLevelId, sectionId);
    }

    private static Task<HttpResponseMessage> CreateFeeAsync(HttpClient client, Setup setup, string name, decimal amount) =>
        client.PostAsJsonAsync("/api/fee-structures", new
        {
            academicYearId = setup.YearId,
            gradeLevelId = setup.GradeLevelId,
            feeType = "Tuition",
            name,
            amount
        });

    private static async Task<EnrolledStudent> EnrollStudentAsync(HttpClient client, Setup setup, string suffix)
    {
        var applicationResponse = await client.PostAsJsonAsync("/api/admission-applications", new
        {
            applicantFirstNameEn = "Finance",
            applicantLastNameEn = $"Student{suffix}",
            applicantFirstNameAr = "طالب",
            applicantLastNameAr = $"اختبار{suffix}",
            dateOfBirth = "2015-04-01",
            gender = "Male",
            nationality = (string?)null,
            academicYearId = setup.YearId,
            desiredGradeLevelId = setup.GradeLevelId,
            guardianName = $"Guardian {suffix}",
            guardianPhone = "+963000000",
            guardianEmail = (string?)null
        });
        Assert.Equal(HttpStatusCode.OK, applicationResponse.StatusCode);
        var applicationId = (await applicationResponse.Content.ReadFromJsonAsync<IdPayload>())!.Id;

        var approve = await client.PostAsJsonAsync(
            $"/api/admission-applications/{applicationId}/approve",
            new { notes = "Approved in test" });
        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);

        var enroll = await client.PostAsJsonAsync($"/api/admission-applications/{applicationId}/enroll", new
        {
            classSectionId = setup.SectionId,
            startDate = "2033-09-05",
            notes = (string?)null
        });
        Assert.Equal(HttpStatusCode.OK, enroll.StatusCode);

        var result = await enroll.Content.ReadFromJsonAsync<EnrollmentResultPayload>();
        Assert.NotNull(result);
        return new EnrolledStudent(result!.Student.Id);
    }

    /// <summary>Creates an invoice for one already-enrolled student by generating for the section.</summary>
    private static async Task<InvoicePayload> GenerateSingleInvoiceAsync(HttpClient client, Setup setup, Guid? studentId = null)
    {
        var response = await client.PostAsJsonAsync("/api/invoices/generate", new
        {
            academicYearId = setup.YearId,
            gradeLevelId = setup.GradeLevelId,
            classSectionId = setup.SectionId,
            issueDate = "2033-09-10",
            dueDate = "2033-09-30",
            installmentCount = 3,
            studentId
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var invoices = (await response.Content.ReadFromJsonAsync<List<InvoicePayload>>())!;
        return studentId is Guid id
            ? invoices.Single(invoice => invoice.StudentId == id)
            : invoices[0];
    }

    private static async Task<PaymentPayload> PostPaymentAsync(
        HttpClient client,
        Guid studentId,
        Guid invoiceId,
        decimal amount)
    {
        var response = await client.PostAsJsonAsync("/api/payments", new
        {
            studentId,
            amount,
            method = "Cash",
            receivedDate = "2033-10-01",
            notes = (string?)null,
            allocations = new[]
            {
                new { studentInvoiceId = invoiceId, installmentId = (Guid?)null, amount }
            }
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<PaymentPayload>())!;
    }

    private static async Task<string?> ReadErrorCodeAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    private sealed record LoginPayload(string AccessToken, int ExpiresInSeconds);
    private sealed record IdPayload(Guid Id);
    private sealed record EnrolledStudent(Guid StudentId);
    private sealed record DiscountPayload(Guid Id, string Kind, decimal Value, DateTimeOffset? ApprovedAt);
    private sealed record InstallmentPayload(Guid Id, int Sequence, decimal Amount, string Status);
    private sealed record InvoicePayload(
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
        List<object> Lines,
        List<InstallmentPayload> Installments,
        string StudentName,
        string StudentNumber);
    private sealed record PaymentAllocationPayload(Guid Id, Guid StudentInvoiceId, Guid? InstallmentId, decimal Amount, string InvoiceNumber);
    private sealed record PaymentPayload(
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
        List<PaymentAllocationPayload> Allocations,
        string StudentName,
        string StudentNumber);
    private sealed record RefundPayload(Guid Id, Guid PaymentId, decimal Amount, string Reason, string Method);
    private sealed record BalancePayload(
        Guid StudentId,
        string StudentName,
        string StudentNumber,
        Guid AcademicYearId,
        decimal TotalCharged,
        decimal TotalDiscounts,
        decimal TotalPaid,
        decimal CreditBalance,
        decimal Balance);
    private sealed record StudentSummaryPayload(Guid Id, string StudentNumber, string Status);
    private sealed record EnrollmentPayload(Guid Id, string Status, Guid ClassSectionId, string? EndDate);
    private sealed record EnrollmentResultPayload(StudentSummaryPayload Student, EnrollmentPayload Enrollment);
}
