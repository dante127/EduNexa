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

public sealed class AttendanceApiTests(SchoolOsAppFactory factory) : IClassFixture<SchoolOsAppFactory>
{
    private const string DefaultPassword = "Password1X";
    private static int _gradeSequence = 600;

    [Fact]
    public async Task ListSessions_Unauthenticated_Returns401()
    {
        using var client = CreateRawClient();

        var response = await client.GetAsync("/api/attendance/sessions");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Teacher_WithNoAssignment_CannotCreateSessionForAnotherSection()
    {
        using var admin = await CreateAuthenticatedClientAsync(SchoolOsRoles.SchoolAdmin);
        var setup = await CreateSetupAsync(admin);
        var teacherStaff = await CreateStaffAsync(admin, "UnassignedTeacher");
        using var teacher = await CreateTeacherClientAsync(teacherStaff.Id);

        var response = await teacher.PostAsJsonAsync("/api/attendance/sessions", new
        {
            classSectionId = setup.SectionId,
            attendanceDate = "2033-09-05",
            sessionType = "Daily",
            periodNumber = (int?)null,
            subjectId = (Guid?)null,
            takenByStaffId = teacherStaff.Id
        });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("attendance_scope_violation", await ReadErrorCodeAsync(response));
    }

    [Fact]
    public async Task DailyAndPeriodSessions_FollowConfiguredMode_AndPreventDuplicates()
    {
        using var admin = await CreateAuthenticatedClientAsync(SchoolOsRoles.SchoolAdmin);
        var setup = await CreateSetupAsync(admin);
        var staff = await CreateStaffAsync(admin, "ModeOwner");
        await UpdateSchoolSettingsAsync(admin, attendanceMode: "Daily", staffAttendanceEnabled: false);

        var daily = await CreateSessionAsync(admin, setup.SectionId, staff.Id, "2033-09-06", "Daily", null, null);
        Assert.Equal(HttpStatusCode.OK, daily.StatusCode);
        var dailySession = await daily.Content.ReadFromJsonAsync<SessionPayload>();
        Assert.NotNull(dailySession);
        Assert.Equal("Daily", dailySession!.SessionType);

        // A second daily session for the same section/date must be rejected even though
        // period_number is NULL (the app check and the NULLS NOT DISTINCT index both guard it).
        var duplicate = await CreateSessionAsync(admin, setup.SectionId, staff.Id, "2033-09-06", "Daily", null, null);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal("duplicate_attendance_session", await ReadErrorCodeAsync(duplicate));

        // Period sessions are disabled while the school runs Daily mode.
        var periodDisabled = await CreateSessionAsync(admin, setup.SectionId, staff.Id, "2033-09-06", "Period", 1, null);
        Assert.Equal(HttpStatusCode.Conflict, periodDisabled.StatusCode);
        Assert.Equal("attendance_mode_disabled", await ReadErrorCodeAsync(periodDisabled));

        await UpdateSchoolSettingsAsync(admin, attendanceMode: "Both", staffAttendanceEnabled: false);
        var subject = await CreateSubjectAsync(admin);
        await CreateAssignmentAsync(admin, setup.YearId, staff.Id, subject, setup.SectionId);

        var periodOne = await CreateSessionAsync(admin, setup.SectionId, staff.Id, "2033-09-06", "Period", 1, subject);
        Assert.Equal(HttpStatusCode.OK, periodOne.StatusCode);

        var periodTwo = await CreateSessionAsync(admin, setup.SectionId, staff.Id, "2033-09-06", "Period", 2, subject);
        Assert.Equal(HttpStatusCode.OK, periodTwo.StatusCode);

        var list = await admin.GetAsync(
            $"/api/attendance/sessions?classSectionId={setup.SectionId}&from=2033-09-06&to=2033-09-06");
        var sessions = await list.Content.ReadFromJsonAsync<List<SessionPayload>>();
        Assert.NotNull(sessions);
        Assert.Equal(3, sessions!.Count);
    }

    [Fact]
    public async Task AttendanceSubmission_EnforcesEnrollment_DuplicatesAndSummaryCounts()
    {
        using var admin = await CreateAuthenticatedClientAsync(SchoolOsRoles.SchoolAdmin);
        var setup = await CreateSetupAsync(admin);
        var staff = await CreateStaffAsync(admin, "Recorder");
        await UpdateSchoolSettingsAsync(admin, attendanceMode: "Both", staffAttendanceEnabled: false);

        var student = await EnrollStudentAsync(admin, setup, "Att");
        var outsider = await EnrollStudentAsync(admin, await CreateSetupAsync(admin), "Outsider");

        var session = await CreateSessionAsync(admin, setup.SectionId, staff.Id, "2033-09-07", "Daily", null, null);
        var sessionId = (await session.Content.ReadFromJsonAsync<SessionPayload>())!.Id;

        // A student enrolled elsewhere cannot be recorded in this section's session.
        var notEnrolled = await SubmitAttendanceAsync(admin, sessionId, [
            new { studentId = outsider.StudentId, status = "Present", minutesLate = (int?)null, reason = (string?)null, note = (string?)null }
        ]);
        Assert.Equal(HttpStatusCode.Conflict, notEnrolled.StatusCode);
        Assert.Equal("student_not_enrolled", await ReadErrorCodeAsync(notEnrolled));

        var submit = await SubmitAttendanceAsync(admin, sessionId, [
            new { studentId = student.StudentId, status = "Absent", minutesLate = (int?)null, reason = "Sick", note = (string?)null }
        ]);
        Assert.Equal(HttpStatusCode.OK, submit.StatusCode);

        var records = await admin.GetAsync($"/api/attendance/sessions/{sessionId}/records");
        var list = await records.Content.ReadFromJsonAsync<List<RecordPayload>>();
        Assert.NotNull(list);
        var record = Assert.Single(list!);
        Assert.Equal("Absent", record.Status);
        Assert.Equal(student.StudentId, record.StudentId);

        var duplicateEntry = await SubmitAttendanceAsync(admin, sessionId, [
            new { studentId = student.StudentId, status = "Present", minutesLate = (int?)null, reason = (string?)null, note = (string?)null },
            new { studentId = student.StudentId, status = "Present", minutesLate = (int?)null, reason = (string?)null, note = (string?)null }
        ]);
        Assert.Equal(HttpStatusCode.Conflict, duplicateEntry.StatusCode);
        Assert.Equal("duplicate_attendance_entry", await ReadErrorCodeAsync(duplicateEntry));

        var correct = await admin.PostAsJsonAsync($"/api/attendance/records/{record.Id}/correct", new
        {
            status = "Present",
            minutesLate = (int?)null,
            reason = "Guardian corrected the reason"
        });
        Assert.Equal(HttpStatusCode.OK, correct.StatusCode);
        var corrected = await correct.Content.ReadFromJsonAsync<RecordPayload>();
        Assert.Equal("Present", corrected!.Status);
        Assert.Equal("Guardian corrected the reason", corrected.CorrectionReason);
        Assert.NotNull(corrected.CorrectedAt);

        var summary = await admin.GetAsync(
            $"/api/attendance/students/{student.StudentId}/summary?from=2033-09-01&to=2033-09-30");
        var summaryBody = await summary.Content.ReadFromJsonAsync<SummaryPayload>();
        Assert.Equal(1, summaryBody!.Present);
        Assert.Equal(0, summaryBody.Absent);
        Assert.Equal(1, summaryBody.Total);
    }

    [Fact]
    public async Task TeacherCorrections_AreLimitedToOwnRecords_AndTheConfiguredWindow()
    {
        using var admin = await CreateAuthenticatedClientAsync(SchoolOsRoles.SchoolAdmin);
        var setup = await CreateSetupAsync(admin);
        var subject = await CreateSubjectAsync(admin);
        var teacherStaff = await CreateStaffAsync(admin, "WindowTeacher");
        await CreateAssignmentAsync(admin, setup.YearId, teacherStaff.Id, subject, setup.SectionId);
        await UpdateSchoolSettingsAsync(admin, attendanceMode: "Both", staffAttendanceEnabled: false);
        using var teacher = await CreateTeacherClientAsync(teacherStaff.Id);

        var student = await EnrollStudentAsync(admin, setup, "Win");

        var session = await CreateSessionAsync(
            admin, setup.SectionId, teacherStaff.Id, "2033-09-08", "Period", 1, subject);
        Assert.Equal(HttpStatusCode.OK, session.StatusCode);
        var sessionId = (await session.Content.ReadFromJsonAsync<SessionPayload>())!.Id;

        var submit = await SubmitAttendanceAsync(teacher, sessionId, [
            new { studentId = student.StudentId, status = "Present", minutesLate = (int?)null, reason = (string?)null, note = (string?)null }
        ]);
        Assert.Equal(HttpStatusCode.OK, submit.StatusCode);

        var records = await teacher.GetAsync($"/api/attendance/sessions/{sessionId}/records");
        var record = (await records.Content.ReadFromJsonAsync<List<RecordPayload>>())![0];

        var correction = await teacher.PostAsJsonAsync($"/api/attendance/records/{record.Id}/correct", new
        {
            status = "Late",
            minutesLate = 12,
            reason = "Bus was late"
        });
        Assert.Equal(HttpStatusCode.OK, correction.StatusCode);
        var corrected = await correction.Content.ReadFromJsonAsync<RecordPayload>();
        Assert.Equal("Late", corrected!.Status);
        Assert.Equal(12, corrected.MinutesLate);

        // A correction without a reason is rejected.
        var noReason = await teacher.PostAsJsonAsync($"/api/attendance/records/{record.Id}/correct", new
        {
            status = "Present",
            minutesLate = (int?)null,
            reason = ""
        });
        Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);

        // Age the record past the configured 48h window: the teacher is locked out, admin is not.
        await AgeRecordAsync(record.Id, TimeSpan.FromHours(72));
        var afterWindow = await teacher.PostAsJsonAsync($"/api/attendance/records/{record.Id}/correct", new
        {
            status = "Present",
            minutesLate = (int?)null,
            reason = "Too late"
        });
        Assert.Equal(HttpStatusCode.Conflict, afterWindow.StatusCode);
        Assert.Equal("correction_window_closed", await ReadErrorCodeAsync(afterWindow));

        var byAdmin = await admin.PostAsJsonAsync($"/api/attendance/records/{record.Id}/correct", new
        {
            status = "Excused",
            minutesLate = (int?)null,
            reason = "Medical note supplied"
        });
        Assert.Equal(HttpStatusCode.OK, byAdmin.StatusCode);
        var adminCorrected = await byAdmin.Content.ReadFromJsonAsync<RecordPayload>();
        Assert.Equal("Excused", adminCorrected!.Status);

        // A teacher cannot correct a record recorded by someone else.
        var otherTeacher = await CreateStaffAsync(admin, "OtherTeacher");
        using var other = await CreateTeacherClientAsync(otherTeacher.Id);
        var foreign = await other.PostAsJsonAsync($"/api/attendance/records/{record.Id}/correct", new
        {
            status = "Present",
            minutesLate = (int?)null,
            reason = "Not mine"
        });
        Assert.Equal(HttpStatusCode.Conflict, foreign.StatusCode);
        Assert.Equal("correction_not_allowed", await ReadErrorCodeAsync(foreign));
    }

    [Fact]
    public async Task StaffAttendance_IsConfigGated_AndRecordableByAdminWithoutStaffProfile()
    {
        using var admin = await CreateAuthenticatedClientAsync(SchoolOsRoles.SchoolAdmin);
        var staff = await CreateStaffAsync(admin, "StaffAtt");

        await UpdateSchoolSettingsAsync(admin, attendanceMode: "Daily", staffAttendanceEnabled: false);
        var disabled = await admin.PostAsJsonAsync("/api/attendance/staff", new
        {
            attendanceDate = "2033-09-09",
            entries = new[] { new { staffMemberId = staff.Id, status = "Present", note = (string?)null } }
        });
        Assert.Equal(HttpStatusCode.Conflict, disabled.StatusCode);
        Assert.Equal("staff_attendance_disabled", await ReadErrorCodeAsync(disabled));

        await UpdateSchoolSettingsAsync(admin, attendanceMode: "Daily", staffAttendanceEnabled: true);
        var submit = await admin.PostAsJsonAsync("/api/attendance/staff", new
        {
            attendanceDate = "2033-09-09",
            entries = new[] { new { staffMemberId = staff.Id, status = "Absent", note = "Sick leave" } }
        });
        Assert.Equal(HttpStatusCode.OK, submit.StatusCode);

        var list = await admin.GetAsync("/api/attendance/staff?from=2033-09-09&to=2033-09-09");
        var rows = await list.Content.ReadFromJsonAsync<List<StaffAttendancePayload>>();
        Assert.NotNull(rows);
        var row = Assert.Single(rows!, item => item.StaffMemberId == staff.Id);
        Assert.Equal("Absent", row.Status);
        Assert.Equal("Sick leave", row.Note);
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

    /// <summary>Creates a Teacher-role account linked to an existing staff profile.</summary>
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

        var email = $"attendance-{Guid.NewGuid():N}@test.local";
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

    /// <summary>Backdates a record's creation time to simulate an elapsed correction window.</summary>
    private async Task AgeRecordAsync(Guid recordId, TimeSpan age)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var record = await db.AttendanceRecords.SingleAsync(candidate => candidate.Id == recordId);
        record.CreatedAt = DateTimeOffset.UtcNow - age;
        await db.SaveChangesAsync();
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

    private static async Task<Guid> CreateSubjectAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync("/api/subjects", new
        {
            code = $"ATT-{Guid.NewGuid():N}"[..12],
            nameEn = "Science",
            nameAr = "علوم"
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

    private static async Task UpdateSchoolSettingsAsync(
        HttpClient client,
        string attendanceMode,
        bool staffAttendanceEnabled)
    {
        var current = await client.GetAsync("/api/school-settings");
        Assert.Equal(HttpStatusCode.OK, current.StatusCode);
        var settings = await current.Content.ReadFromJsonAsync<SettingsPayload>();
        Assert.NotNull(settings);

        var update = await client.PutAsJsonAsync("/api/school-settings", new
        {
            nameEn = settings!.NameEn,
            nameAr = settings.NameAr,
            timezone = settings.Timezone,
            defaultLocale = settings.DefaultLocale,
            currencyCode = settings.CurrencyCode,
            address = settings.Address,
            logoPath = settings.LogoPath,
            phone = settings.Phone,
            email = settings.Email,
            attendanceMode,
            staffAttendanceEnabled,
            teacherCorrectionWindowHours = 48
        });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
    }

    private static Task<HttpResponseMessage> CreateSessionAsync(
        HttpClient client,
        Guid classSectionId,
        Guid takenByStaffId,
        string attendanceDate,
        string sessionType,
        int? periodNumber,
        Guid? subjectId) =>
        client.PostAsJsonAsync("/api/attendance/sessions", new
        {
            classSectionId,
            attendanceDate,
            sessionType,
            periodNumber,
            subjectId,
            takenByStaffId
        });

    private static Task<HttpResponseMessage> SubmitAttendanceAsync(
        HttpClient client,
        Guid sessionId,
        object[] entries) =>
        client.PostAsJsonAsync($"/api/attendance/sessions/{sessionId}/records", new { entries });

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
    private sealed record SettingsPayload(
        Guid Id,
        string NameEn,
        string NameAr,
        string Timezone,
        string DefaultLocale,
        string CurrencyCode,
        string? Address,
        string? LogoPath,
        string? Phone,
        string? Email,
        string AttendanceMode,
        bool StaffAttendanceEnabled,
        int TeacherCorrectionWindowHours);
    private sealed record SessionPayload(
        Guid Id,
        Guid ClassSectionId,
        DateOnly AttendanceDate,
        string SessionType,
        int? PeriodNumber,
        Guid? SubjectId,
        Guid TakenByStaffId,
        DateTimeOffset? LockedAt);
    private sealed record RecordPayload(
        Guid Id,
        Guid AttendanceSessionId,
        Guid StudentId,
        DateOnly AttendanceDate,
        string Status,
        int? MinutesLate,
        string? Reason,
        DateTimeOffset? CorrectedAt,
        string? CorrectionReason);
    private sealed record SummaryPayload(
        Guid StudentId,
        int Present,
        int Absent,
        int Late,
        int Excused,
        int Total);
    private sealed record StaffAttendancePayload(
        Guid StaffMemberId,
        string EmployeeNumber,
        string DisplayName,
        DateOnly AttendanceDate,
        string Status,
        string? Note);
}
