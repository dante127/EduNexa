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

public sealed class TimetableApiTests(SchoolOsAppFactory factory) : IClassFixture<SchoolOsAppFactory>
{
    private const string DefaultPassword = "Password1X";
    private static int _gradeSequence = 500;

    [Fact]
    public async Task ListSlots_Unauthenticated_Returns401()
    {
        using var client = CreateRawClient();

        var response = await client.GetAsync("/api/timetable/slots");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Teacher_CannotViewOrManageTimetable()
    {
        using var teacher = await CreateAuthenticatedClientAsync(SchoolOsRoles.Teacher);

        var list = await teacher.GetAsync("/api/timetable/slots");
        Assert.Equal(HttpStatusCode.Forbidden, list.StatusCode);

        var workload = await teacher.GetAsync("/api/timetable/workload?academicYearId=" + Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Forbidden, workload.StatusCode);
    }

    [Fact]
    public async Task CreateSlot_OverlapAndEligibilityRulesAreEnforced()
    {
        using var admin = await CreateAuthenticatedClientAsync(SchoolOsRoles.SchoolAdmin);
        var setup = await CreateSetupAsync(admin);
        var subjectId = await CreateSubjectAsync(admin);
        var classroomOne = await CreateClassroomAsync(admin, "101");
        var classroomTwo = await CreateClassroomAsync(admin, "102");
        var staff = await CreateStaffDtoAsync(admin, "Teacher");
        await CreateAssignmentAsync(admin, setup.YearId, staff.Id, subjectId, setup.SectionId);

        var first = await admin.PostAsJsonAsync("/api/timetable/slots", new
        {
            academicYearId = setup.YearId,
            academicTermId = setup.TermId,
            classSectionId = setup.SectionId,
            subjectId,
            staffMemberId = staff.Id,
            classroomId = classroomOne.Id,
            dayOfWeek = 0,
            startTime = "08:00",
            endTime = "09:00"
        });
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var slot = await first.Content.ReadFromJsonAsync<SlotPayload>();
        Assert.NotNull(slot);

        // Same teacher, overlapping time in another classroom/section is rejected.
        var sectionTwo = await CreateSectionAsync(admin, setup.YearId, setup.GradeLevelId);
        await CreateAssignmentAsync(admin, setup.YearId, staff.Id, subjectId, sectionTwo);
        var classroomThree = await CreateClassroomAsync(admin, "103");
        var overlapStaff = await admin.PostAsJsonAsync("/api/timetable/slots", new
        {
            academicYearId = setup.YearId,
            academicTermId = setup.TermId,
            classSectionId = sectionTwo,
            subjectId,
            staffMemberId = staff.Id,
            classroomId = classroomThree.Id,
            dayOfWeek = 0,
            startTime = "08:30",
            endTime = "09:30"
        });
        Assert.Equal(HttpStatusCode.Conflict, overlapStaff.StatusCode);
        Assert.Equal("timetable_overlap", await ReadErrorCodeAsync(overlapStaff));

        // Same classroom at a different section but overlapping time is rejected.
        var staffTwo = await CreateStaffDtoAsync(admin, "RoomClash");
        await CreateAssignmentAsync(admin, setup.YearId, staffTwo.Id, subjectId, sectionTwo);
        var overlapRoom = await admin.PostAsJsonAsync("/api/timetable/slots", new
        {
            academicYearId = setup.YearId,
            academicTermId = setup.TermId,
            classSectionId = sectionTwo,
            subjectId,
            staffMemberId = staffTwo.Id,
            classroomId = classroomOne.Id,
            dayOfWeek = 0,
            startTime = "08:45",
            endTime = "09:45"
        });
        Assert.Equal(HttpStatusCode.Conflict, overlapRoom.StatusCode);
        Assert.Equal("timetable_overlap", await ReadErrorCodeAsync(overlapRoom));

        // Same section at a different classroom but overlapping time is rejected.
        var staffThree = await CreateStaffDtoAsync(admin, "SectionClash");
        await CreateAssignmentAsync(admin, setup.YearId, staffThree.Id, subjectId, setup.SectionId);
        var overlapSection = await admin.PostAsJsonAsync("/api/timetable/slots", new
        {
            academicYearId = setup.YearId,
            academicTermId = setup.TermId,
            classSectionId = setup.SectionId,
            subjectId,
            staffMemberId = staffThree.Id,
            classroomId = classroomTwo.Id,
            dayOfWeek = 0,
            startTime = "08:50",
            endTime = "09:50"
        });
        Assert.Equal(HttpStatusCode.Conflict, overlapSection.StatusCode);
        Assert.Equal("timetable_overlap", await ReadErrorCodeAsync(overlapSection));

        // Teacher not assigned to the subject/section is rejected.
        var unassigned = await CreateStaffDtoAsync(admin, "Unassigned");
        var notAssigned = await admin.PostAsJsonAsync("/api/timetable/slots", new
        {
            academicYearId = setup.YearId,
            academicTermId = setup.TermId,
            classSectionId = setup.SectionId,
            subjectId,
            staffMemberId = unassigned.Id,
            classroomId = classroomTwo.Id,
            dayOfWeek = 1,
            startTime = "10:00",
            endTime = "11:00"
        });
        Assert.Equal(HttpStatusCode.Conflict, notAssigned.StatusCode);
        Assert.Equal("teacher_not_assigned", await ReadErrorCodeAsync(notAssigned));

        var list = await admin.GetAsync($"/api/timetable/slots?academicYearId={setup.YearId}");
        var slots = await list.Content.ReadFromJsonAsync<List<SlotPayload>>();
        Assert.NotNull(slots);
        Assert.Single(slots!);
        Assert.Equal(slot!.Id, slots![0].Id);

        var remove = await admin.DeleteAsync($"/api/timetable/slots/{slot.Id}");
        Assert.Equal(HttpStatusCode.NoContent, remove.StatusCode);

        var listAfter = await admin.GetAsync($"/api/timetable/slots?academicYearId={setup.YearId}");
        var remaining = await listAfter.Content.ReadFromJsonAsync<List<SlotPayload>>();
        Assert.Empty(remaining!);
    }

    [Fact]
    public async Task Workload_ReportsAssignmentsAndWeeklyPeriods()
    {
        using var admin = await CreateAuthenticatedClientAsync(SchoolOsRoles.SchoolAdmin);
        var setup = await CreateSetupAsync(admin);
        var subject = await CreateSubjectAsync(admin);
        var classroom = await CreateClassroomAsync(admin, "201");
        var staff = await CreateStaffDtoAsync(admin, "Load");
        await CreateAssignmentAsync(admin, setup.YearId, staff.Id, subject, setup.SectionId);

        var create = await admin.PostAsJsonAsync("/api/timetable/slots", new
        {
            academicYearId = setup.YearId,
            academicTermId = setup.TermId,
            classSectionId = setup.SectionId,
            subjectId = subject,
            staffMemberId = staff.Id,
            classroomId = classroom.Id,
            dayOfWeek = 2,
            startTime = "09:00",
            endTime = "09:45"
        });
        Assert.Equal(HttpStatusCode.OK, create.StatusCode);

        var response = await admin.GetAsync($"/api/timetable/workload?academicYearId={setup.YearId}");
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);
        Assert.DoesNotContain("Internal server error", body);
        var rows = await response.Content.ReadFromJsonAsync<List<WorkloadPayload>>();
        Assert.NotNull(rows);
        var row = Assert.Single(rows!, item => item.StaffMemberId == staff.Id);
        Assert.Equal(1, row.AssignmentCount);
        Assert.Equal(1, row.PeriodsPerWeek);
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

        var email = $"timetable-{Guid.NewGuid():N}@test.local";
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

    private sealed record Setup(Guid YearId, Guid TermId, Guid GradeLevelId, Guid SectionId);

    private static async Task<Setup> CreateSetupAsync(HttpClient client)
    {
        var sequence = Interlocked.Increment(ref _gradeSequence);

        var yearResponse = await client.PostAsJsonAsync("/api/academic-years", new
        {
            name = NewName("Y"),
            startDate = "2032-09-01",
            endDate = "2033-06-30"
        });
        Assert.Equal(HttpStatusCode.OK, yearResponse.StatusCode);
        var yearId = (await yearResponse.Content.ReadFromJsonAsync<IdPayload>())!.Id;

        var termResponse = await client.PostAsJsonAsync($"/api/academic-years/{yearId}/terms", new
        {
            name = "Term 1",
            sequence = 1,
            startDate = "2032-09-01",
            endDate = "2032-12-31"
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

    private static async Task<Guid> CreateSectionAsync(HttpClient client, Guid yearId, Guid gradeLevelId)
    {
        var response = await client.PostAsJsonAsync("/api/sections", new
        {
            academicYearId = yearId,
            gradeLevelId,
            name = "B",
            capacity = 30
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<IdPayload>())!.Id;
    }

    private static async Task<Guid> CreateSubjectAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync("/api/subjects", new
        {
            code = $"SUB-{Guid.NewGuid():N}"[..12],
            nameEn = "Mathematics",
            nameAr = "رياضيات"
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<IdPayload>())!.Id;
    }

    private static async Task<ClassroomPayload> CreateClassroomAsync(HttpClient client, string name)
    {
        var response = await client.PostAsJsonAsync("/api/classrooms", new
        {
            name = $"{name}-{Guid.NewGuid():N}"[..20],
            capacity = 30
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ClassroomPayload>())!;
    }

    private static async Task<StaffPayload> CreateStaffDtoAsync(HttpClient client, string lastName)
    {
        var response = await client.PostAsJsonAsync("/api/staff", new
        {
            employeeNumber = (string?)null,
            firstNameEn = "Test",
            lastNameEn = $"Staff{lastName}"[..Math.Min(110, lastName.Length + 5)],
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

    private static async Task<string?> ReadErrorCodeAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    private sealed record LoginPayload(string AccessToken, int ExpiresInSeconds);
    private sealed record IdPayload(Guid Id);
    private sealed record StaffPayload(Guid Id, string EmployeeNumber);
    private sealed record ClassroomPayload(Guid Id, string Name);
    private sealed record SlotPayload(
        Guid Id,
        Guid AcademicYearId,
        Guid AcademicTermId,
        Guid ClassSectionId,
        Guid SubjectId,
        Guid StaffMemberId,
        Guid ClassroomId,
        int DayOfWeek,
        TimeOnly StartTime,
        TimeOnly EndTime);
    private sealed record WorkloadPayload(
        Guid StaffMemberId,
        string EmployeeNumber,
        string DisplayName,
        int AssignmentCount,
        int PeriodsPerWeek);
}
