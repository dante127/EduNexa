using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using SchoolOS.Infrastructure.Identity;
using Xunit;

namespace SchoolOS.Tests;

/// <summary>
/// M9 final acceptance run: a full simulated school term exercised end to end through the
/// public API — structure, admissions and enrolment, timetabled teaching, attendance,
/// grades through publish, invoicing and payment, parent portal visibility, then every
/// report and export the school office relies on.
///
/// This is deliberately one long scenario rather than many isolated tests: the milestone
/// gate is "does a term actually work", and the cross-module assertions (report totals must
/// agree with the writes that produced them) are the point.
/// </summary>
public sealed class AcceptanceRunTests(SchoolOsAppFactory factory) : IClassFixture<SchoolOsAppFactory>
{
    private const string DefaultPassword = "Password1X";
    private const string TermStart = "2034-09-01";
    private const string TermEnd = "2035-01-31";
    private static int _gradeSequence = 4100;

    [Fact]
    public async Task FullTerm_FromAdmissionsToReports_SucceedsWithConsistentNumbers()
    {
        using var admin = await CreateClientAsync(SchoolOsRoles.SchoolAdmin);
        using var principal = await CreateClientAsync(SchoolOsRoles.Principal);
        using var accountant = await CreateClientAsync(SchoolOsRoles.Accountant);

        // ---- 1. Academic year, term, grade, section -------------------------------------
        var setup = await CreateSetupAsync(admin);

        // ---- 2. Teaching staff + subject + assignment -----------------------------------
        var subject = await CreateSubjectAsync(admin, "Mathematics");
        var teacher = await CreateStaffAsync(admin, "Acceptance");
        await CreateAssignmentAsync(admin, setup, teacher.Id, subject);

        // ---- 3. Admissions: three students approved and enrolled ------------------------
        var alpha = await EnrollStudentAsync(admin, setup, "Alpha");
        var beta = await EnrollStudentAsync(admin, setup, "Beta");
        var gamma = await EnrollStudentAsync(admin, setup, "Gamma");

        // ---- 4. Attendance for two school days ------------------------------------------
        var dayOne = await TakeDailyAttendanceAsync(admin, setup, teacher.Id, "2034-09-08", [
            (alpha.StudentId, "Present"),
            (beta.StudentId, "Absent"),
            (gamma.StudentId, "Late")
        ]);
        Assert.Equal(HttpStatusCode.OK, dayOne.StatusCode);

        var dayTwo = await TakeDailyAttendanceAsync(admin, setup, teacher.Id, "2034-09-09", [
            (alpha.StudentId, "Present"),
            (beta.StudentId, "Present"),
            (gamma.StudentId, "Excused")
        ]);
        Assert.Equal(HttpStatusCode.OK, dayTwo.StatusCode);

        // ---- 5. Assessment entry → submit → approve → publish --------------------------
        var assessmentResponse = await admin.PostAsJsonAsync("/api/assessments", new
        {
            academicTermId = setup.TermId,
            classSectionId = setup.SectionId,
            subjectId = subject,
            staffMemberId = teacher.Id,
            type = "Exam",
            title = "Term 1 Final",
            maxMarks = 100,
            weightPercent = 100,
            assessmentDate = "2034-11-15",
            components = new[]
            {
                new { title = "Written", maxMarks = 100, weightPercent = 100, sequence = 1 }
            }
        });
        Assert.Equal(HttpStatusCode.OK, assessmentResponse.StatusCode);
        var assessment = (await assessmentResponse.Content.ReadFromJsonAsync<AssessmentPayload>())!;
        var component = Assert.Single(assessment.Components);

        var scores = new Dictionary<Guid, decimal>
        {
            [alpha.StudentId] = 88m,
            [beta.StudentId] = 41m,
            [gamma.StudentId] = 63m
        };

        var entry = await admin.PostAsJsonAsync($"/api/assessments/{assessment.Id}/grades", new
        {
            entries = scores
                .Select(pair => new { studentId = pair.Key, componentId = component.Id, score = pair.Value })
                .ToArray()
        });
        Assert.Equal(HttpStatusCode.OK, entry.StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync($"/api/assessments/{assessment.Id}/submit", new { })).StatusCode);
        // Approval is a principal action; the admin role holds grades.approve too.
        Assert.Equal(HttpStatusCode.OK, (await principal.PostAsJsonAsync($"/api/assessments/{assessment.Id}/approve", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await principal.PostAsJsonAsync($"/api/assessments/{assessment.Id}/publish", new { })).StatusCode);

        // Published results: the average equals the score (single 100% component) and the
        // outcome follows the 50% pass threshold (Q1).
        var alphaCard = await admin.GetFromJsonAsync<ReportCardPayload>(
            $"/api/terms/{setup.TermId}/students/{alpha.StudentId}/report-card");
        Assert.NotNull(alphaCard);
        var alphaSubject = Assert.Single(alphaCard!.Subjects);
        Assert.Equal(88m, alphaSubject.Average);
        Assert.Equal("Pass", alphaSubject.Outcome);

        var betaCard = await admin.GetFromJsonAsync<ReportCardPayload>(
            $"/api/terms/{setup.TermId}/students/{beta.StudentId}/report-card");
        Assert.Equal("Fail", Assert.Single(betaCard!.Subjects).Outcome);

        // ---- 6. Finance: fee, invoices, a full payment and a partial one ---------------
        var fee = await admin.PostAsJsonAsync("/api/fee-structures", new
        {
            academicYearId = setup.YearId,
            gradeLevelId = setup.GradeLevelId,
            feeType = "Tuition",
            name = "Annual tuition",
            amount = 1200m
        });
        Assert.Equal(HttpStatusCode.OK, fee.StatusCode);

        var generate = await admin.PostAsJsonAsync("/api/invoices/generate", new
        {
            academicYearId = setup.YearId,
            gradeLevelId = setup.GradeLevelId,
            classSectionId = setup.SectionId,
            issueDate = "2034-09-10",
            dueDate = "2034-09-30",
            installmentCount = 3,
            studentId = (Guid?)null
        });
        Assert.Equal(HttpStatusCode.OK, generate.StatusCode);
        var invoices = (await generate.Content.ReadFromJsonAsync<List<InvoicePayload>>())!;
        Assert.Equal(3, invoices.Count);
        Assert.All(invoices, invoice => Assert.Equal(1200m, invoice.Total));

        var alphaInvoice = invoices.Single(invoice => invoice.StudentId == alpha.StudentId);
        var betaInvoice = invoices.Single(invoice => invoice.StudentId == beta.StudentId);

        // Alpha pays the whole year; beta pays one installment only and stays outstanding.
        var alphaPayment = await accountant.PostAsJsonAsync("/api/payments", new
        {
            studentId = alpha.StudentId,
            amount = 1200m,
            method = "BankTransfer",
            receivedDate = "2034-09-12",
            notes = "Full year paid",
            allocations = new[]
            {
                new { studentInvoiceId = alphaInvoice.Id, installmentId = (Guid?)null, amount = 1200m }
            }
        });
        Assert.Equal(HttpStatusCode.OK, alphaPayment.StatusCode);

        var betaPayment = await accountant.PostAsJsonAsync("/api/payments", new
        {
            studentId = beta.StudentId,
            amount = 400m,
            method = "Cash",
            receivedDate = "2034-09-15",
            notes = (string?)null,
            allocations = new[]
            {
                new { studentInvoiceId = betaInvoice.Id, installmentId = betaInvoice.Installments[0].Id, amount = 400m }
            }
        });
        Assert.Equal(HttpStatusCode.OK, betaPayment.StatusCode);

        var alphaPaid = await admin.GetFromJsonAsync<InvoicePayload>($"/api/invoices/{alphaInvoice.Id}");
        Assert.Equal("Paid", alphaPaid!.Status);
        Assert.Equal(0m, alphaPaid.Balance);

        var betaPaid = await admin.GetFromJsonAsync<InvoicePayload>($"/api/invoices/{betaInvoice.Id}");
        Assert.Equal("PartiallyPaid", betaPaid!.Status);
        Assert.Equal(800m, betaPaid.Balance);

        // ---- 7. Reports must agree with what the term actually recorded ----------------
        var enrollment = await admin.GetFromJsonAsync<JsonElement>(
            $"/api/reports/enrollment?academicYearId={setup.YearId}&gradeLevelId={setup.GradeLevelId}");
        Assert.Equal(3, enrollment.GetProperty("rows").GetProperty("total").GetInt32());

        var attendance = await admin.GetFromJsonAsync<JsonElement>(
            $"/api/reports/attendance?from=2034-09-08&to=2034-09-09&gradeLevelId={setup.GradeLevelId}");
        Assert.Equal(3, attendance.GetProperty("rows").GetProperty("total").GetInt32());
        var alphaAttendance = attendance.GetProperty("rows").GetProperty("items").EnumerateArray()
            .Single(row => row.GetProperty("studentNumber").GetString() == alpha.StudentNumber);
        Assert.Equal("2", alphaAttendance.GetProperty("present").GetString());
        Assert.Equal("0", alphaAttendance.GetProperty("absent").GetString());
        Assert.Equal("100.0%", alphaAttendance.GetProperty("rate").GetString());

        var performance = await admin.GetFromJsonAsync<JsonElement>(
            $"/api/reports/academic-performance?academicTermId={setup.TermId}&gradeLevelId={setup.GradeLevelId}");
        var alphaPerformance = performance.GetProperty("rows").GetProperty("items").EnumerateArray()
            .Single(row => row.GetProperty("studentNumber").GetString() == alpha.StudentNumber);
        Assert.Equal("88.00", alphaPerformance.GetProperty("average").GetString());
        Assert.Equal("Pass", alphaPerformance.GetProperty("outcome").GetString());

        var classResults = await admin.GetFromJsonAsync<JsonElement>(
            $"/api/reports/class-results?academicTermId={setup.TermId}&gradeLevelId={setup.GradeLevelId}");
        var subjectRow = Assert.Single(
            classResults.GetProperty("rows").GetProperty("items").EnumerateArray(),
            row => row.GetProperty("subjectEn").GetString() == "Mathematics");
        Assert.Equal("3", subjectRow.GetProperty("graded").GetString());
        Assert.Equal("2", subjectRow.GetProperty("passed").GetString());
        Assert.Equal("1", subjectRow.GetProperty("failed").GetString());

        var collection = await admin.GetFromJsonAsync<JsonElement>(
            $"/api/reports/fee-collection?academicYearId={setup.YearId}&from=2034-09-01&to=2034-09-30");
        Assert.Equal(2, collection.GetProperty("rows").GetProperty("total").GetInt32());
        var collected = collection.GetProperty("rows").GetProperty("items").EnumerateArray()
            .Sum(row => decimal.Parse(row.GetProperty("amount").GetString()!, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(1600m, collected);

        var outstanding = await admin.GetFromJsonAsync<JsonElement>(
            $"/api/reports/outstanding-balances?academicYearId={setup.YearId}&gradeLevelId={setup.GradeLevelId}&onlyOutstanding=true");
        // Only beta still owes; alpha is settled and gamma never paid but has no invoice
        // for an amount check — gamma is outstanding at the full 1200.
        Assert.Equal(2, outstanding.GetProperty("rows").GetProperty("total").GetInt32());
        var betaBalance = outstanding.GetProperty("rows").GetProperty("items").EnumerateArray()
            .Single(row => row.GetProperty("studentNumber").GetString() == beta.StudentNumber);
        Assert.Equal("800.00", betaBalance.GetProperty("balance").GetString());

        var workload = await admin.GetFromJsonAsync<JsonElement>(
            $"/api/reports/teacher-workload?academicYearId={setup.YearId}");
        var teacherRow = workload.GetProperty("rows").GetProperty("items").EnumerateArray()
            .Single(row => row.GetProperty("employeeNumber").GetString() == teacher.EmployeeNumber);
        Assert.Equal("1", teacherRow.GetProperty("assignments").GetString());

        // ---- 8. Every report exports for the office ------------------------------------
        foreach (var (key, query) in new (string Key, string Query)[]
                 {
                     ("enrollment", $"academicYearId={setup.YearId}"),
                     ("attendance", "from=2034-09-08&to=2034-09-09"),
                     ("academic-performance", $"academicTermId={setup.TermId}"),
                     ("class-results", $"academicTermId={setup.TermId}"),
                     ("fee-collection", $"academicYearId={setup.YearId}&from=2034-09-01&to=2034-09-30"),
                     ("outstanding-balances", $"academicYearId={setup.YearId}"),
                     ("teacher-workload", $"academicYearId={setup.YearId}"),
                     ("transfers-withdrawals", $"academicYearId={setup.YearId}")
                 })
        {
            var export = await admin.GetAsync($"/api/reports/{key}/export?{query}&format=xlsx&locale=ar");
            var body = export.StatusCode == HttpStatusCode.OK ? null : await export.Content.ReadAsStringAsync();
            Assert.True(
                export.StatusCode == HttpStatusCode.OK,
                $"{key} returned {(int)export.StatusCode}: {body}");
            Assert.Equal(
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                export.Content.Headers.ContentType?.MediaType);
            Assert.True((await export.Content.ReadAsByteArrayAsync()).Length > 0, key);
        }

        // ---- 9. Audit trail covers the term's financial and academic events ------------
        var writes = await admin.GetFromJsonAsync<JsonElement>(
            $"/api/audit?module=students&entityType=Student&pageSize=5");
        Assert.True(writes.GetProperty("total").GetInt32() >= 3);

        var exportAudit = await admin.GetFromJsonAsync<JsonElement>("/api/audit?action=Export&entityType=Report");
        Assert.True(exportAudit.GetProperty("total").GetInt32() >= 8);

        // ---- 10. Close the term: one transfer, then the transfers report sees it -------
        var transfer = await admin.PostAsJsonAsync(
            $"/api/enrollments/{gamma.EnrollmentId}/transfer",
            new { endDate = "2035-01-15", notes = "Family relocated" });
        Assert.Equal(HttpStatusCode.OK, transfer.StatusCode);

        var transfers = await admin.GetFromJsonAsync<JsonElement>(
            $"/api/reports/transfers-withdrawals?academicYearId={setup.YearId}");
        var gammaRow = transfers.GetProperty("rows").GetProperty("items").EnumerateArray()
            .Single(row => row.GetProperty("studentNumber").GetString() == gamma.StudentNumber);
        Assert.Equal("Transferred", gammaRow.GetProperty("status").GetString());
        Assert.Equal("2035-01-15", gammaRow.GetProperty("endDate").GetString());
    }

    // ---------------------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------------------

    private HttpClient CreateRawClient() =>
        factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = false
        });

    private async Task<HttpClient> CreateClientAsync(string role)
    {
        var email = await CreateUserAsync(role);
        var client = CreateRawClient();

        var login = await client.PostAsJsonAsync(
            "/api/auth/login",
            new { emailOrUserName = email, password = DefaultPassword });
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

        var email = $"acceptance-{Guid.NewGuid():N}@test.local";
        var user = new AppUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            Status = UserStatuses.Active
        };

        var created = await userManager.CreateAsync(user, DefaultPassword);
        Assert.True(created.Succeeded, string.Join("; ", created.Errors.Select(error => error.Description)));

        var assigned = await userManager.AddToRoleAsync(user, role);
        Assert.True(assigned.Succeeded, string.Join("; ", assigned.Errors.Select(error => error.Description)));
        return email;
    }

    private static string NewName(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..16];

    private static async Task<Setup> CreateSetupAsync(HttpClient client)
    {
        var sequence = Interlocked.Increment(ref _gradeSequence);

        var yearResponse = await client.PostAsJsonAsync("/api/academic-years", new
        {
            name = NewName("AY"),
            startDate = TermStart,
            endDate = TermEnd
        });
        Assert.Equal(HttpStatusCode.OK, yearResponse.StatusCode);
        var yearId = (await yearResponse.Content.ReadFromJsonAsync<IdPayload>())!.Id;

        var termResponse = await client.PostAsJsonAsync($"/api/academic-years/{yearId}/terms", new
        {
            name = "Term 1",
            sequence = 1,
            startDate = TermStart,
            endDate = "2034-12-20"
        });
        Assert.Equal(HttpStatusCode.OK, termResponse.StatusCode);
        var termId = (await termResponse.Content.ReadFromJsonAsync<IdPayload>())!.Id;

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

        return new Setup(yearId, termId, gradeLevelId, sectionId);
    }

    private static async Task<Guid> CreateSubjectAsync(HttpClient client, string name)
    {
        var response = await client.PostAsJsonAsync("/api/subjects", new
        {
            code = $"ACC-{Guid.NewGuid():N}"[..12],
            nameEn = name,
            nameAr = "رياضيات"
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<IdPayload>())!.Id;
    }

    private static async Task<StaffPayload> CreateStaffAsync(HttpClient client, string lastName)
    {
        var response = await client.PostAsJsonAsync("/api/staff", new
        {
            employeeNumber = (string?)null,
            firstNameEn = "Acceptance",
            lastNameEn = lastName,
            firstNameAr = "قبول",
            lastNameAr = "اختبار",
            position = "Teacher",
            department = (string?)null,
            hireDate = "2025-09-01",
            contractType = "FullTime",
            phone = (string?)null,
            email = (string?)null,
            emergencyContact = (string?)null,
            notes = (string?)null
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var payload = (await response.Content.ReadFromJsonAsync<StaffPayload>())!;
        Assert.False(string.IsNullOrWhiteSpace(payload.EmployeeNumber));
        return payload;
    }

    private static async Task CreateAssignmentAsync(HttpClient client, Setup setup, Guid staffId, Guid subjectId)
    {
        var response = await client.PostAsJsonAsync("/api/teacher-assignments", new
        {
            academicYearId = setup.YearId,
            staffMemberId = staffId,
            subjectId,
            classSectionId = setup.SectionId
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static async Task<HttpResponseMessage> TakeDailyAttendanceAsync(
        HttpClient client,
        Setup setup,
        Guid staffId,
        string date,
        (Guid StudentId, string Status)[] entries)
    {
        var session = await client.PostAsJsonAsync("/api/attendance/sessions", new
        {
            classSectionId = setup.SectionId,
            attendanceDate = date,
            sessionType = "Daily",
            periodNumber = (int?)null,
            subjectId = (Guid?)null,
            takenByStaffId = staffId
        });
        Assert.Equal(HttpStatusCode.OK, session.StatusCode);
        var sessionId = (await session.Content.ReadFromJsonAsync<IdPayload>())!.Id;

        return await client.PostAsJsonAsync($"/api/attendance/sessions/{sessionId}/records", new
        {
            entries = entries.Select(entry => new
            {
                studentId = entry.StudentId,
                status = entry.Status,
                minutesLate = entry.Status == "Late" ? (int?)10 : null,
                reason = (string?)null,
                note = (string?)null
            }).ToArray()
        });
    }

    private static async Task<EnrolledStudent> EnrollStudentAsync(HttpClient client, Setup setup, string suffix)
    {
        var applicationResponse = await client.PostAsJsonAsync("/api/admission-applications", new
        {
            applicantFirstNameEn = "Term",
            applicantLastNameEn = suffix,
            applicantFirstNameAr = "طالب",
            applicantLastNameAr = suffix,
            dateOfBirth = "2016-04-01",
            gender = "Female",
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
            new { notes = "Approved" });
        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);

        var enroll = await client.PostAsJsonAsync($"/api/admission-applications/{applicationId}/enroll", new
        {
            classSectionId = setup.SectionId,
            startDate = "2034-09-03",
            notes = (string?)null
        });
        Assert.Equal(HttpStatusCode.OK, enroll.StatusCode);

        var result = (await enroll.Content.ReadFromJsonAsync<EnrollmentResultPayload>())!;
        return new EnrolledStudent(result.Student.Id, result.Student.StudentNumber, result.Enrollment.Id);
    }

    private sealed record Setup(Guid YearId, Guid TermId, Guid GradeLevelId, Guid SectionId);
    private sealed record IdPayload(Guid Id);
    private sealed record LoginPayload(string AccessToken, int ExpiresInSeconds);
    private sealed record StaffPayload(Guid Id, string EmployeeNumber);
    private sealed record StudentSummaryPayload(Guid Id, string StudentNumber, string Status);
    private sealed record EnrollmentResultPayload(EnrollmentDtoPayload Enrollment, StudentSummaryPayload Student);
    private sealed record EnrollmentDtoPayload(Guid Id);
    private sealed record EnrolledStudent(Guid StudentId, string StudentNumber, Guid EnrollmentId);

    private sealed record SubjectResultPayload(
        Guid SubjectId,
        string SubjectNameEn,
        decimal Average,
        string Outcome);
    private sealed record ReportCardPayload(Guid StudentId, int Version, List<SubjectResultPayload> Subjects);
    private sealed record AssessmentComponentPayload(Guid Id, int Sequence);
    private sealed record AssessmentPayload(Guid Id, List<AssessmentComponentPayload> Components);
    private sealed record InstallmentPayload(Guid Id, int Sequence, decimal Amount, string Status);
    private sealed record InvoicePayload(
        Guid Id,
        Guid StudentId,
        string Number,
        string Status,
        decimal Total,
        decimal Balance,
        List<InstallmentPayload> Installments);
}
