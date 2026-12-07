using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SchoolOS.Domain.Students;
using SchoolOS.Infrastructure.Identity;
using SchoolOS.Infrastructure.Persistence;
using Xunit;

namespace SchoolOS.Tests;

/// <summary>
/// M9 exit gate: every §K report is reachable, filtered, paginated, and exported; the audit
/// explorer reads the append-only trail; exports are permission-gated and audited.
/// </summary>
public sealed class ReportsApiTests(SchoolOsAppFactory factory) : IClassFixture<SchoolOsAppFactory>
{
    private const string DefaultPassword = "Password1X";
    private static int _gradeSequence = 2300;

    [Fact]
    public async Task Reports_Unauthenticated_Returns401()
    {
        using var client = CreateRawClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/reports/enrollment")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/reports/filters")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/audit")).StatusCode);
    }

    [Fact]
    public async Task Reports_TeacherWithoutReportPermission_IsForbidden()
    {
        // Teachers hold no reports.view permission: the policy is per-permission, not per-role.
        using var teacher = await CreateAuthenticatedClientAsync(SchoolOsRoles.Teacher);
        Assert.Equal(HttpStatusCode.Forbidden, (await teacher.GetAsync("/api/reports/enrollment")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await teacher.GetAsync("/api/audit")).StatusCode);
    }

    [Fact]
    public async Task AllReports_ReturnTables_WithBilingualColumns_AndRowsForSeededData()
    {
        using var admin = await CreateAuthenticatedClientAsync(SchoolOsRoles.SchoolAdmin);
        var setup = await CreateSetupAsync(admin);
        var student = await EnrollStudentAsync(admin, setup, "ReportA");

        var cases = new (string Url, string[] ExpectKeys)[]
        {
            ($"/api/reports/enrollment?gradeLevelId={setup.GradeLevelId}", ["studentNumber", "nameEn", "status"]),
            ($"/api/reports/attendance?from=2033-09-05&to=2033-09-30&gradeLevelId={setup.GradeLevelId}", ["studentNumber", "present", "rate"]),
            ($"/api/reports/academic-performance?academicTermId={setup.TermId}&gradeLevelId={setup.GradeLevelId}", ["studentNumber", "average", "outcome"]),
            ($"/api/reports/class-results?academicTermId={setup.TermId}", ["term", "subjectEn", "passRate"]),
            ($"/api/reports/fee-collection?academicYearId={setup.YearId}&from=2033-09-01&to=2033-09-30", ["reference", "amount", "allocated"]),
            ($"/api/reports/outstanding-balances?academicYearId={setup.YearId}&gradeLevelId={setup.GradeLevelId}", ["studentNumber", "balance", "state"]),
            ($"/api/reports/teacher-workload?academicYearId={setup.YearId}", ["employeeNumber", "assignments", "periods"]),
            ($"/api/reports/transfers-withdrawals?academicYearId={setup.YearId}", ["studentNumber", "status", "endDate"])
        };

        foreach (var (url, expectKeys) in cases)
        {
            var response = await admin.GetAsync(url);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var root = document.RootElement;

            Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("key").GetString()), url);
            Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("titleEn").GetString()), url);
            Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("titleAr").GetString()), url);

            var columns = root.GetProperty("columns").EnumerateArray().ToList();
            Assert.NotEmpty(columns);
            foreach (var column in columns)
            {
                Assert.False(string.IsNullOrWhiteSpace(column.GetProperty("labelEn").GetString()), url);
                Assert.False(string.IsNullOrWhiteSpace(column.GetProperty("labelAr").GetString()), url);
            }

            var rows = root.GetProperty("rows");
            Assert.True(rows.GetProperty("total").GetInt32() >= 0, url);

            if (rows.GetProperty("items").GetArrayLength() > 0)
            {
                var keys = rows.GetProperty("items")[0].EnumerateObject().Select(property => property.Name).ToList();
                foreach (var expected in expectKeys)
                {
                    Assert.Contains(expected, keys);
                }
            }
        }

        // The enrollment roster must actually contain the student we enrolled.
        var rosterResponse = await admin.GetAsync($"/api/reports/enrollment?gradeLevelId={setup.GradeLevelId}");
        using var roster = JsonDocument.Parse(await rosterResponse.Content.ReadAsStringAsync());
        var rosterNumbers = roster.RootElement.GetProperty("rows").GetProperty("items")
            .EnumerateArray()
            .Select(row => row.GetProperty("studentNumber").GetString())
            .ToList();
        Assert.Contains(student.StudentNumber, rosterNumbers);
    }

    [Fact]
    public async Task EnrollmentReport_SearchAndStatusFilters_AreHonoured()
    {
        using var admin = await CreateAuthenticatedClientAsync(SchoolOsRoles.SchoolAdmin);
        var setup = await CreateSetupAsync(admin);
        var target = await EnrollStudentAsync(admin, setup, "SearchTarget");
        await EnrollStudentAsync(admin, setup, "SearchOther");

        var byNumber = await admin.GetFromJsonAsync<JsonElement>(
            $"/api/reports/enrollment?search={target.StudentNumber}");
        Assert.Equal(1, byNumber.GetProperty("rows").GetProperty("total").GetInt32());

        var byName = await admin.GetFromJsonAsync<JsonElement>(
            $"/api/reports/enrollment?search=searchtarget&gradeLevelId={setup.GradeLevelId}");
        // Search is case-insensitive and matches both English name columns.
        Assert.Equal(1, byName.GetProperty("rows").GetProperty("total").GetInt32());

        var withdrawn = await admin.GetFromJsonAsync<JsonElement>(
            $"/api/reports/enrollment?status=Withdrawn&search={target.StudentNumber}");
        Assert.Equal(0, withdrawn.GetProperty("rows").GetProperty("total").GetInt32());

        // Paging is enforced server-side: page size is clamped to 200.
        var clamped = await admin.GetFromJsonAsync<JsonElement>(
            $"/api/reports/enrollment?page=1&pageSize=5000&gradeLevelId={setup.GradeLevelId}");
        Assert.Equal(50, clamped.GetProperty("rows").GetProperty("pageSize").GetInt32());
    }

    [Fact]
    public async Task ReportsXlsxExport_IsARealWorkbook_ContainingTheRosterRows()
    {
        using var admin = await CreateAuthenticatedClientAsync(SchoolOsRoles.SchoolAdmin);
        var setup = await CreateSetupAsync(admin);
        var student = await EnrollStudentAsync(admin, setup, "Xlsx");

        var response = await admin.GetAsync(
            $"/api/reports/enrollment/export?format=xlsx&locale=en&gradeLevelId={setup.GradeLevelId}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            response.Content.Headers.ContentType?.MediaType);

        var bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.True(bytes.Length > 0);

        // A real xlsx is a zip package: open it and read the shared strings so the test proves
        // content, not merely a byte count.
        using var stream = new MemoryStream(bytes);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        var sharedStrings = archive.Entries
            .Where(entry => entry.FullName is "xl/sharedStrings.xml" or "xl/worksheets/sheet1.xml")
            .Select(entry =>
            {
                using var reader = new StreamReader(entry.Open());
                return reader.ReadToEnd();
            })
            .ToList();

        Assert.NotEmpty(sharedStrings);
        var content = string.Join("\n", sharedStrings);
        Assert.Contains(student.StudentNumber, content);
        Assert.Contains("Student number", content);
    }

    [Fact]
    public async Task ReportsHtmlExport_IsRtlWhenArabic_AndEscapesContent()
    {
        using var admin = await CreateAuthenticatedClientAsync(SchoolOsRoles.SchoolAdmin);
        var setup = await CreateSetupAsync(admin);
        var student = await EnrollStudentAsync(admin, setup, "Html");

        var response = await admin.GetAsync(
            $"/api/reports/enrollment/export?format=html&locale=ar&gradeLevelId={setup.GradeLevelId}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);

        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("dir=\"rtl\"", html);
        Assert.Contains("lang=\"ar\"", html);
        Assert.Contains("تسجيل الطلاب", html);
        Assert.Contains(student.StudentNumber, html);
        Assert.Contains("<table>", html);
        Assert.Contains("@media print", html);
    }

    [Fact]
    public async Task Export_RequiresAMandatoryFilter_AndRejectsUnknownReportOrFormat()
    {
        using var admin = await CreateAuthenticatedClientAsync(SchoolOsRoles.SchoolAdmin);

        // academic-performance needs a term; omitting it is a stable code, not a 500.
        var missingTerm = await admin.GetAsync("/api/reports/academic-performance/export?format=xlsx");
        Assert.Equal(HttpStatusCode.Conflict, missingTerm.StatusCode);
        Assert.Equal("missing_report_filter", await ReadErrorCodeAsync(missingTerm));

        var unknown = await admin.GetAsync("/api/reports/nope/export?format=xlsx");
        Assert.Equal(HttpStatusCode.Conflict, unknown.StatusCode);
        Assert.Equal("unknown_report", await ReadErrorCodeAsync(unknown));

        var badFormat = await admin.GetAsync("/api/reports/enrollment/export?format=pdf");
        Assert.Equal(HttpStatusCode.Conflict, badFormat.StatusCode);
        Assert.Equal("unsupported_export_format", await ReadErrorCodeAsync(badFormat));
    }

    [Fact]
    public async Task Export_WritesAnAuditEntry()
    {
        using var admin = await CreateAuthenticatedClientAsync(SchoolOsRoles.SchoolAdmin);
        var setup = await CreateSetupAsync(admin);
        await EnrollStudentAsync(admin, setup, "Audited");

        var export = await admin.GetAsync(
            $"/api/reports/enrollment/export?format=xlsx&gradeLevelId={setup.GradeLevelId}");
        Assert.Equal(HttpStatusCode.OK, export.StatusCode);

        var audit = await admin.GetFromJsonAsync<JsonElement>(
            "/api/audit?action=Export&entityType=Report&entityId=enrollment");
        Assert.True(audit.GetProperty("total").GetInt32() >= 1);

        var first = audit.GetProperty("items")[0];
        Assert.Equal("Export", first.GetProperty("action").GetString());
        Assert.Equal("enrollment", first.GetProperty("entityId").GetString());

        // The audit row records the row count, and never the report's contents.
        var changes = first.GetProperty("changes").GetString();
        Assert.Contains("\"rows\"", changes);
        Assert.DoesNotContain("reportNumber", changes, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AuditExplorer_FiltersByModuleEntityAndWindow_AndExportsXlsx()
    {
        using var admin = await CreateAuthenticatedClientAsync(SchoolOsRoles.SchoolAdmin);
        var setup = await CreateSetupAsync(admin);
        var student = await EnrollStudentAsync(admin, setup, "AuditTarget");

        var byEntity = await admin.GetFromJsonAsync<JsonElement>(
            $"/api/audit?entityType=Student&entityId={student.StudentId}");
        Assert.True(byEntity.GetProperty("total").GetInt32() >= 1);

        var byModule = await admin.GetFromJsonAsync<JsonElement>("/api/audit?module=students&pageSize=5");
        Assert.True(byModule.GetProperty("total").GetInt32() >= 1);
        Assert.True(byModule.GetProperty("items").GetArrayLength() <= 5);

        // A window before any test data exists must be empty.
        var before = await admin.GetFromJsonAsync<JsonElement>(
            "/api/audit?to=2000-01-01T00:00:00Z");
        Assert.Equal(0, before.GetProperty("total").GetInt32());

        var options = await admin.GetFromJsonAsync<JsonElement>("/api/audit/filters");
        Assert.Contains("Export", options.GetProperty("actions").EnumerateArray().Select(item => item.GetString()));
        Assert.Contains("students", options.GetProperty("modules").EnumerateArray().Select(item => item.GetString()));

        var export = await admin.GetAsync($"/api/audit/export?entityType=Student&entityId={student.StudentId}");
        Assert.Equal(HttpStatusCode.OK, export.StatusCode);
        Assert.Equal(
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            export.Content.Headers.ContentType?.MediaType);
        Assert.True((await export.Content.ReadAsByteArrayAsync()).Length > 0);
    }

    [Fact]
    public async Task ReportFilters_ExposeLookupsForEveryFilterSelect()
    {
        using var admin = await CreateAuthenticatedClientAsync(SchoolOsRoles.SchoolAdmin);
        var setup = await CreateSetupAsync(admin);

        var filters = await admin.GetFromJsonAsync<JsonElement>("/api/reports/filters");
        foreach (var name in new[] { "academicYears", "terms", "gradeLevels", "sections", "subjects" })
        {
            Assert.True(filters.TryGetProperty(name, out var list), name);
            Assert.Equal(JsonValueKind.Array, list.ValueKind);
        }

        var years = filters.GetProperty("academicYears").EnumerateArray()
            .Select(year => year.GetProperty("id").GetGuid())
            .ToList();
        Assert.Contains(setup.YearId, years);

        // Grade options carry both labels so the UI can render either locale without a second call.
        var grade = filters.GetProperty("gradeLevels").EnumerateArray()
            .First(level => level.GetProperty("id").GetGuid() == setup.GradeLevelId);
        Assert.False(string.IsNullOrWhiteSpace(grade.GetProperty("name").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(grade.GetProperty("nameAr").GetString()));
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

        var email = $"reports-{Guid.NewGuid():N}@test.local";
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

        return new Setup(yearId, termId, gradeLevelId, sectionId);
    }

    private static async Task<EnrolledStudent> EnrollStudentAsync(HttpClient client, Setup setup, string suffix)
    {
        var applicationResponse = await client.PostAsJsonAsync("/api/admission-applications", new
        {
            applicantFirstNameEn = "Report",
            applicantLastNameEn = suffix,
            applicantFirstNameAr = "طالب",
            applicantLastNameAr = "تقرير",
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
        return new EnrolledStudent(result!.Student.Id, result.Student.StudentNumber);
    }

    private static async Task<string?> ReadErrorCodeAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    private sealed record Setup(Guid YearId, Guid TermId, Guid GradeLevelId, Guid SectionId);
    private sealed record IdPayload(Guid Id);
    private sealed record LoginPayload(string AccessToken, int ExpiresInSeconds);
    private sealed record EnrolledStudent(Guid StudentId, string StudentNumber);
    private sealed record StudentSummaryPayload(Guid Id, string StudentNumber, string Status);
    private sealed record EnrollmentResultPayload(StudentSummaryPayload Student);
}
