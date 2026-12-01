using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SchoolOS.Domain.Academics;
using SchoolOS.Infrastructure.Identity;
using SchoolOS.Infrastructure.Persistence;
using Xunit;

namespace SchoolOS.Tests;

public sealed class AcademicsApiTests(SchoolOsAppFactory factory) : IClassFixture<SchoolOsAppFactory>
{
    private const string DefaultPassword = "Password1X";
    private static int _gradeSequence = 900;

    [Fact]
    public async Task Assessments_Unauthenticated_Returns401()
    {
        using var client = CreateRawClient();
        var response = await client.GetAsync("/api/assessments");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task AssessmentWeights_MustSumTo100_AndRejectInvalidComponentSums()
    {
        using var admin = await CreateAuthenticatedClientAsync(SchoolOsRoles.SchoolAdmin);
        var setup = await CreateSetupAsync(admin);
        var subject = await CreateSubjectAsync(admin, "Math");
        var staff = await CreateStaffAsync(admin, "Weights");

        // Components that do not sum to 100 are rejected.
        var badComponents = await admin.PostAsJsonAsync("/api/assessments", new
        {
            academicTermId = setup.TermId,
            classSectionId = setup.SectionId,
            subjectId = subject,
            staffMemberId = staff.Id,
            type = "Exam",
            title = "Midterm",
            maxMarks = 100,
            weightPercent = 60,
            assessmentDate = "2033-10-15",
            components = new[]
            {
                new { title = "Part A", maxMarks = 50, weightPercent = 30, sequence = 1 },
                new { title = "Part B", maxMarks = 50, weightPercent = 30, sequence = 2 }
            }
        });
        Assert.Equal(HttpStatusCode.Conflict, badComponents.StatusCode);
        Assert.Equal("invalid_component_weight_sum", await ReadErrorCodeAsync(badComponents));

        var first = await CreateAssessmentAsync(admin, setup, subject, staff.Id, "Midterm", 60, [
            new { title = "Part A", maxMarks = 100, weightPercent = 100, sequence = 1 }
        ], "2033-10-15");
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        // Section/subject/term weight total cannot exceed 100.
        var over = await CreateAssessmentAsync(admin, setup, subject, staff.Id, "Final", 50, [
            new { title = "Final", maxMarks = 100, weightPercent = 100, sequence = 1 }
        ], "2033-11-20");
        Assert.Equal(HttpStatusCode.Conflict, over.StatusCode);
        Assert.Equal("invalid_assessment_weight_sum", await ReadErrorCodeAsync(over));

        var second = await CreateAssessmentAsync(admin, setup, subject, staff.Id, "Final", 40, [
            new { title = "Final", maxMarks = 100, weightPercent = 100, sequence = 1 }
        ], "2033-11-20");
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
    }

    [Fact]
    public async Task TeacherAssessmentScope_IsEnforced()
    {
        using var admin = await CreateAuthenticatedClientAsync(SchoolOsRoles.SchoolAdmin);
        var setup = await CreateSetupAsync(admin);
        var subject = await CreateSubjectAsync(admin, "Physics");
        var owner = await CreateStaffAsync(admin, "Owner");
        var other = await CreateStaffAsync(admin, "Other");
        await CreateAssignmentAsync(admin, setup.YearId, owner.Id, subject, setup.SectionId);

        using var ownerClient = await CreateTeacherClientAsync(owner.Id);
        using var otherClient = await CreateTeacherClientAsync(other.Id);

        var created = await CreateAssessmentAsync(ownerClient, setup, subject, owner.Id, "Quiz", 50, [
            new { title = "Quiz", maxMarks = 50, weightPercent = 100, sequence = 1 }
        ], "2033-10-16");
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);

        var foreignStaffAssessment = await CreateAssessmentAsync(otherClient, setup, subject, owner.Id, "Foreign", 50, [
            new { title = "Quiz", maxMarks = 50, weightPercent = 100, sequence = 1 }
        ], "2033-10-17");
        Assert.Equal(HttpStatusCode.Conflict, foreignStaffAssessment.StatusCode);
        Assert.Equal("assessment_scope_violation", await ReadErrorCodeAsync(foreignStaffAssessment));
    }

    [Fact]
    public async Task FullWorkflow_EntrySubmitApprovePublish_MaterializesResultsAndProtectsSnapshot()
    {
        using var admin = await CreateAuthenticatedClientAsync(SchoolOsRoles.SchoolAdmin);
        var setup = await CreateSetupAsync(admin);
        var subject = await CreateSubjectAsync(admin, "Biology");
        var teacherStaff = await CreateStaffAsync(admin, "Cycle");
        await CreateAssignmentAsync(admin, setup.YearId, teacherStaff.Id, subject, setup.SectionId);
        using var teacher = await CreateTeacherClientAsync(teacherStaff.Id);
        using var principal = await CreateAuthenticatedClientAsync(SchoolOsRoles.Principal);

        var studentA = await EnrollStudentAsync(admin, setup, "Alpha");
        var studentB = await EnrollStudentAsync(admin, setup, "Beta");

        var assessmentResponse = await CreateAssessmentAsync(teacher, setup, subject, teacherStaff.Id, "Term Exam", 100, [
            new { title = "Theory", maxMarks = 50, weightPercent = 60, sequence = 1 },
            new { title = "Practical", maxMarks = 50, weightPercent = 40, sequence = 2 }
        ], "2033-10-20");
        Assert.Equal(HttpStatusCode.OK, assessmentResponse.StatusCode);
        var assessment = (await assessmentResponse.Content.ReadFromJsonAsync<AssessmentPayload>())!;
        var theory = assessment.Components.Single(c => c.Sequence == 1);
        var practical = assessment.Components.Single(c => c.Sequence == 2);

        var entry = await teacher.PostAsJsonAsync($"/api/assessments/{assessment.Id}/grades", new
        {
            entries = new object[]
            {
                new { studentId = studentA.StudentId, componentId = theory.Id, score = 40m },
                new { studentId = studentA.StudentId, componentId = practical.Id, score = 30m },
                new { studentId = studentB.StudentId, componentId = theory.Id, score = 20m },
                new { studentId = studentB.StudentId, componentId = practical.Id, score = 15m }
            }
        });
        Assert.Equal(HttpStatusCode.OK, entry.StatusCode);

        // Scores above the component max are rejected.
        var overMax = await teacher.PostAsJsonAsync($"/api/assessments/{assessment.Id}/grades", new
        {
            entries = new object[] { new { studentId = studentA.StudentId, componentId = theory.Id, score = 999m } }
        });
        Assert.Equal(HttpStatusCode.Conflict, overMax.StatusCode);
        Assert.Equal("score_exceeds_max", await ReadErrorCodeAsync(overMax));

        var submit = await teacher.PostAsJsonAsync($"/api/assessments/{assessment.Id}/submit", new { });
        Assert.Equal(HttpStatusCode.OK, submit.StatusCode);

        // Teacher cannot approve.
        var teacherApprove = await teacher.PostAsJsonAsync($"/api/assessments/{assessment.Id}/approve", new { });
        Assert.Equal(HttpStatusCode.Forbidden, teacherApprove.StatusCode);

        var approve = await principal.PostAsJsonAsync($"/api/assessments/{assessment.Id}/approve", new { });
        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);

        var publish = await principal.PostAsJsonAsync($"/api/assessments/{assessment.Id}/publish", new { });
        Assert.Equal(HttpStatusCode.OK, publish.StatusCode);

        var cardResponse = await admin.GetAsync($"/api/terms/{setup.TermId}/students/{studentA.StudentId}/report-card");
        Assert.Equal(HttpStatusCode.OK, cardResponse.StatusCode);
        var card = (await cardResponse.Content.ReadFromJsonAsync<ReportCardPayload>())!;
        Assert.Equal(1, card.Version);
        var subjectResult = Assert.Single(card.Subjects);
        // (40/50*60) + (30/50*40) = 48 + 24 = 72
        Assert.Equal(72m, subjectResult.Average);
        Assert.Equal("Pass", subjectResult.Outcome);

        var cardBRaw = await admin.GetAsync($"/api/terms/{setup.TermId}/students/{studentB.StudentId}/report-card");
        var cardB = (await cardBRaw.Content.ReadFromJsonAsync<ReportCardPayload>())!;
        // (20/50*60) + (15/50*40) = 24 + 12 = 36
        Assert.Equal(36m, cardB.OverallAverage);
        Assert.Equal("Fail", cardB.Subjects[0].Outcome);

        // Published grades are locked to direct entry.
        var lockedEntry = await teacher.PostAsJsonAsync($"/api/assessments/{assessment.Id}/grades", new
        {
            entries = new object[] { new { studentId = studentA.StudentId, componentId = theory.Id, score = 10m } }
        });
        Assert.Equal(HttpStatusCode.Conflict, lockedEntry.StatusCode);
        Assert.Equal("assessment_locked", await ReadErrorCodeAsync(lockedEntry));

        // Grade correction after publication requires the audited flow and a reason.
        var gradesRaw = await admin.GetAsync($"/api/assessments/{assessment.Id}/grades");
        var grades = (await gradesRaw.Content.ReadFromJsonAsync<List<GradePayload>>())!;
        var target = grades.Single(g => g.StudentId == studentA.StudentId && g.ComponentId == theory.Id);

        var noReason = await principal.PostAsJsonAsync($"/api/grades/{target.Id}/correct", new { newScore = 45m, reason = "" });
        Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);

        // Teachers cannot use the post-publication correction flow (approve-level permission).
        var teacherCorrect = await teacher.PostAsJsonAsync($"/api/grades/{target.Id}/correct", new
        {
            newScore = 45m,
            reason = "Misread answer sheet"
        });
        Assert.Equal(HttpStatusCode.Forbidden, teacherCorrect.StatusCode);

        var correct = await principal.PostAsJsonAsync($"/api/grades/{target.Id}/correct", new
        {
            newScore = 45m,
            reason = "Misread answer sheet"
        });
        Assert.Equal(HttpStatusCode.OK, correct.StatusCode);

        var changesRaw = await admin.GetAsync($"/api/grades/{target.Id}/changes");
        var changes = (await changesRaw.Content.ReadFromJsonAsync<List<GradeChangePayload>>())!;
        var change = Assert.Single(changes);
        Assert.Equal(40m, change.OldScore);
        Assert.Equal(45m, change.NewScore);
        Assert.Equal("Misread answer sheet", change.Reason);

        // The published snapshot is unchanged until re-approval/re-publication.
        var snapshotRaw = await admin.GetAsync($"/api/terms/{setup.TermId}/students/{studentA.StudentId}/report-card");
        var snapshot = (await snapshotRaw.Content.ReadFromJsonAsync<ReportCardPayload>())!;
        Assert.Equal(72m, snapshot.Subjects[0].Average);

        // Re-run approval + publication to produce a new immutable version.
        var resubmit = await teacher.PostAsJsonAsync($"/api/assessments/{assessment.Id}/submit", new { });
        Assert.Equal(HttpStatusCode.OK, resubmit.StatusCode);
        var reapprove = await principal.PostAsJsonAsync($"/api/assessments/{assessment.Id}/approve", new { });
        Assert.Equal(HttpStatusCode.OK, reapprove.StatusCode);
        var republish = await principal.PostAsJsonAsync($"/api/assessments/{assessment.Id}/publish", new { });
        Assert.Equal(HttpStatusCode.OK, republish.StatusCode);

        var updatedRaw = await admin.GetAsync($"/api/terms/{setup.TermId}/students/{studentA.StudentId}/report-card");
        var updated = (await updatedRaw.Content.ReadFromJsonAsync<ReportCardPayload>())!;
        Assert.Equal(2, updated.Version);
        // (45/50*60) + (30/50*40) = 54 + 24 = 78
        Assert.Equal(78m, updated.Subjects[0].Average);
        Assert.Equal(2, updated.Subjects[0].Version);
    }

    [Fact]
    public async Task GradingPolicy_OneDefaultAndOnePerLevel_Enforced()
    {
        using var admin = await CreateAuthenticatedClientAsync(SchoolOsRoles.SchoolAdmin);
        var setup = await CreateSetupAsync(admin);

        var defaultPolicy = await admin.PostAsJsonAsync("/api/grading-policies", new
        {
            gradeLevelId = (Guid?)null,
            nameEn = "Default",
            nameAr = "افتراضي",
            passMark = 50m,
            roundingMode = "HalfUp",
            displayDecimals = 2
        });
        Assert.Equal(HttpStatusCode.OK, defaultPolicy.StatusCode);

        var duplicateDefault = await admin.PostAsJsonAsync("/api/grading-policies", new
        {
            gradeLevelId = (Guid?)null,
            nameEn = "Second Default",
            nameAr = "ثاني",
            passMark = 60m,
            roundingMode = "HalfEven",
            displayDecimals = 1
        });
        Assert.Equal(HttpStatusCode.Conflict, duplicateDefault.StatusCode);
        Assert.Equal("duplicate_grading_policy", await ReadErrorCodeAsync(duplicateDefault));

        var levelPolicy = await admin.PostAsJsonAsync("/api/grading-policies", new
        {
            gradeLevelId = setup.GradeLevelId,
            nameEn = "Grade Policy",
            nameAr = "سياسة الصف",
            passMark = 55m,
            roundingMode = "HalfUp",
            displayDecimals = 2
        });
        Assert.Equal(HttpStatusCode.OK, levelPolicy.StatusCode);

        var duplicateLevel = await admin.PostAsJsonAsync("/api/grading-policies", new
        {
            gradeLevelId = setup.GradeLevelId,
            nameEn = "Grade Policy 2",
            nameAr = "ثانية",
            passMark = 65m,
            roundingMode = "Floor",
            displayDecimals = 0
        });
        Assert.Equal(HttpStatusCode.Conflict, duplicateLevel.StatusCode);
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

    private async Task<HttpClient> CreateTeacherClientAsync(Guid staffId)
    {
        var email = await CreateUserAsync(SchoolOsRoles.Teacher);
        using (var scope = factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var user = await userManager.FindByEmailAsync(email);
            Assert.NotNull(user);

            using var admin = await CreateAuthenticatedClientAsync(SchoolOsRoles.SchoolAdmin);
            var link = await admin.PutAsJsonAsync($"/api/staff/{staffId}/user", new { userId = user!.Id });
            Assert.Equal(HttpStatusCode.OK, link.StatusCode);
        }

        var client = CreateRawClient();
        var login = await client.PostAsJsonAsync("/api/auth/login", new { emailOrUserName = email, password = DefaultPassword });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var payload = await login.Content.ReadFromJsonAsync<LoginPayload>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", payload!.AccessToken);
        return client;
    }

    private async Task<string> CreateUserAsync(string role)
    {
        using var scope = factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();

        var email = $"academics-{Guid.NewGuid():N}@test.local";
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

    private sealed record Setup(Guid YearId, Guid GradeLevelId, Guid SectionId, Guid TermId);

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

        var termResponse = await client.PostAsJsonAsync($"/api/academic-years/{yearId}/terms", new
        {
            name = "Term 1",
            sequence = 1,
            startDate = "2033-09-01",
            endDate = "2034-01-31"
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

        return new Setup(yearId, gradeLevelId, sectionId, termId);
    }

    private static async Task<Guid> CreateSubjectAsync(HttpClient client, string name)
    {
        var response = await client.PostAsJsonAsync("/api/subjects", new
        {
            code = $"SUB-{Guid.NewGuid():N}"[..12],
            nameEn = name,
            nameAr = "مادة"
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<IdPayload>())!.Id;
    }

    private static async Task<StaffPayload> CreateStaffAsync(HttpClient client, string lastName)
    {
        var response = await client.PostAsJsonAsync("/api/staff", new
        {
            employeeNumber = (string?)null,
            firstNameEn = "Test",
            lastNameEn = lastName,
            firstNameAr = "موظف",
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
        return (await response.Content.ReadFromJsonAsync<StaffPayload>())!;
    }

    private static async Task CreateAssignmentAsync(
        HttpClient client,
        Guid academicYearId,
        Guid staffMemberId,
        Guid subjectId,
        Guid classSectionId)
    {
        var response = await client.PostAsJsonAsync("/api/teacher-assignments", new
        {
            academicYearId,
            staffMemberId,
            subjectId,
            classSectionId
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static Task<HttpResponseMessage> CreateAssessmentAsync(
        HttpClient client,
        Setup setup,
        Guid subjectId,
        Guid staffId,
        string title,
        decimal weight,
        object[] components,
        string date) =>
        client.PostAsJsonAsync("/api/assessments", new
        {
            academicTermId = setup.TermId,
            classSectionId = setup.SectionId,
            subjectId,
            staffMemberId = staffId,
            type = "Exam",
            title,
            maxMarks = 100,
            weightPercent = weight,
            assessmentDate = date,
            components
        });

    private static async Task<EnrolledStudent> EnrollStudentAsync(HttpClient client, Setup setup, string suffix)
    {
        var applicationResponse = await client.PostAsJsonAsync("/api/admission-applications", new
        {
            applicantFirstNameEn = "Test",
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

    private static async Task<string?> ReadErrorCodeAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    private sealed record LoginPayload(string AccessToken, int ExpiresInSeconds);
    private sealed record IdPayload(Guid Id);
    private sealed record StaffPayload(Guid Id, string EmployeeNumber);
    private sealed record EnrolledStudent(Guid StudentId);
    private sealed record StudentSummaryPayload(Guid Id, string StudentNumber, string Status);
    private sealed record EnrollmentPayload(Guid Id, string Status, Guid ClassSectionId, string? EndDate);
    private sealed record EnrollmentResultPayload(StudentSummaryPayload Student, EnrollmentPayload Enrollment);
    private sealed record ComponentPayload(Guid Id, Guid AssessmentId, string Title, decimal MaxMarks, decimal WeightPercent, int Sequence);
    private sealed record AssessmentPayload(
        Guid Id,
        Guid AcademicTermId,
        Guid ClassSectionId,
        Guid SubjectId,
        Guid StaffMemberId,
        string Type,
        string Title,
        decimal MaxMarks,
        decimal WeightPercent,
        DateOnly AssessmentDate,
        string Status,
        List<ComponentPayload> Components);
    private sealed record GradePayload(
        Guid Id,
        Guid StudentId,
        Guid AssessmentId,
        Guid ComponentId,
        decimal Score,
        string Status);
    private sealed record GradeChangePayload(
        Guid Id,
        Guid GradeId,
        decimal OldScore,
        decimal NewScore,
        string Reason,
        Guid ChangedByUserId,
        DateTimeOffset ChangedAt);
    private sealed record TermSubjectResultPayload(
        Guid Id,
        Guid StudentId,
        Guid AcademicTermId,
        Guid SubjectId,
        string SubjectNameEn,
        string SubjectNameAr,
        decimal Average,
        string Outcome,
        int Version,
        DateTimeOffset ComputedAt);
    private sealed record ReportCardPayload(
        Guid Id,
        Guid StudentId,
        Guid AcademicTermId,
        decimal OverallAverage,
        int Version,
        DateTimeOffset PublishedAt,
        Guid PublishedByUserId,
        List<TermSubjectResultPayload> Subjects);
}
