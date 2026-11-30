using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SchoolOS.Infrastructure.Identity;
using SchoolOS.Infrastructure.Persistence;
using Xunit;

namespace SchoolOS.Tests;

/// <summary>
/// Verifies the audit trail (docs/security-plan.md §9): every change through the API produces
/// an append-only entry with actor, entity, and a field-level diff, and secrets never appear.
/// </summary>
public sealed class AuditLogTests(SchoolOsAppFactory factory) : IClassFixture<SchoolOsAppFactory>
{
    [Fact]
    public async Task EnrollingAStudent_WritesAuditEntries_WithActorAndNoSecrets()
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        var (token, userId) = await CreateAdminAndLoginAsync(client);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var ids = await CreateStructureAsync(client);

        var application = await client.PostAsJsonAsync("/api/admission-applications", new
        {
            applicantFirstNameEn = "Audit",
            applicantLastNameEn = "Trail",
            applicantFirstNameAr = "Audit",
            applicantLastNameAr = "Trail",
            dateOfBirth = "2015-04-01",
            gender = "Male",
            nationality = (string?)null,
            academicYearId = ids.YearId,
            desiredGradeLevelId = ids.GradeId,
            guardianName = "Guardian",
            guardianPhone = "+963900000000",
            guardianEmail = (string?)null
        });
        Assert.Equal(HttpStatusCode.OK, application.StatusCode);
        var applicationId = (await application.Content.ReadFromJsonAsync<IdPayload>())!.Id;

        var approve = await client.PostAsJsonAsync(
            $"/api/admission-applications/{applicationId}/approve",
            new { notes = "approved" });
        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);

        var enroll = await client.PostAsJsonAsync(
            $"/api/admission-applications/{applicationId}/enroll",
            new { classSectionId = ids.SectionId, startDate = "2030-09-05", notes = (string?)null });
        Assert.Equal(HttpStatusCode.OK, enroll.StatusCode);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var entries = await db.AuditLogs
            .AsNoTracking()
            .Where(entry => entry.EntityType == nameof(Domain.Students.Student)
                || entry.EntityType == nameof(Domain.Students.Enrollment))
            .ToListAsync();

        Assert.NotEmpty(entries);
        Assert.All(entries, entry =>
        {
            Assert.Equal(userId, entry.ActorUserId);
            Assert.False(string.IsNullOrWhiteSpace(entry.ActorDisplay));
            Assert.False(string.IsNullOrWhiteSpace(entry.EntityId));
            Assert.Contains(entry.Action, new[] { "Added", "Modified", "Deleted" });
            Assert.Equal("students", entry.Module);
        });

        // A student is created by enrollment, and the application transitions to Enrolled.
        Assert.Contains(entries, entry =>
            entry.EntityType == nameof(Domain.Students.Student) && entry.Action == "Added");
        Assert.Contains(entries, entry =>
            entry.EntityType == nameof(Domain.Students.Enrollment) && entry.Action == "Added");

        // No secret material ever reaches the trail.
        var serialized = string.Join("\n", entries.Select(entry => entry.Changes));
        Assert.DoesNotContain("PasswordHash", serialized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SecurityStamp", serialized, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task FailedLoginAndForbiddenRequest_WriteSecurityEvents()
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });

        var badLogin = await client.PostAsJsonAsync(
            "/api/auth/login",
            new { emailOrUserName = "missing@test.local", password = "WrongPassword1!" });
        Assert.Equal(HttpStatusCode.Unauthorized, badLogin.StatusCode);

        var (token, _) = await CreateTeacherAndLoginAsync(client);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var forbidden = await client.GetAsync("/api/staff");
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var events = await db.AuditLogs
            .AsNoTracking()
            .Where(entry => entry.Action == "LoginFailed" || entry.Action == "AccessDenied")
            .ToListAsync();

        Assert.Contains(events, entry => entry.Action == "LoginFailed" && entry.EntityType == "AppUser");
        Assert.Contains(events, entry => entry.Action == "AccessDenied" && entry.EntityType == "HttpRequest");
        Assert.All(events, entry => Assert.DoesNotContain("WrongPassword1!", entry.Changes));
    }

    [Fact]
    public async Task AuditRows_CannotBeUpdatedOrDeleted()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var entry = new Domain.Audit.AuditLogEntry
        {
            Id = Guid.NewGuid(),
            Action = "Added",
            Module = "test",
            EntityType = "TestEntity",
            EntityId = Guid.NewGuid().ToString(),
            Changes = "{}",
            CreatedAt = DateTimeOffset.UtcNow
        };

        db.AuditLogs.Add(entry);
        await db.SaveChangesAsync();

        // Append-only is enforced by a database trigger, so raw SQL must fail too.
        var update = () => db.Database.ExecuteSqlRawAsync(
            "UPDATE audit.audit_logs SET action = 'Modified' WHERE id = {0}", entry.Id);
        var delete = () => db.Database.ExecuteSqlRawAsync(
            "DELETE FROM audit.audit_logs WHERE id = {0}", entry.Id);

        await Assert.ThrowsAnyAsync<Exception>(update);
        await Assert.ThrowsAnyAsync<Exception>(delete);
    }

    private async Task<(string Token, Guid UserId)> CreateAdminAndLoginAsync(HttpClient client)
    {
        using var scope = factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();

        var email = $"audit-{Guid.NewGuid():N}@test.local";
        var user = new AppUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            Status = UserStatuses.Active
        };

        var created = await userManager.CreateAsync(user, "Password1X");
        Assert.True(created.Succeeded, string.Join("; ", created.Errors.Select(error => error.Description)));

        var role = await userManager.AddToRoleAsync(user, SchoolOsRoles.SchoolAdmin);
        Assert.True(role.Succeeded, string.Join("; ", role.Errors.Select(error => error.Description)));

        var login = await client.PostAsJsonAsync("/api/auth/login", new { emailOrUserName = email, password = "Password1X" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        var payload = await login.Content.ReadFromJsonAsync<LoginPayload>();
        Assert.NotNull(payload);

        return (payload!.AccessToken, user.Id);
    }

    private async Task<(string Token, Guid UserId)> CreateTeacherAndLoginAsync(HttpClient client)
    {
        using var scope = factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();

        var email = $"audit-teacher-{Guid.NewGuid():N}@test.local";
        var user = new AppUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            Status = UserStatuses.Active
        };

        var created = await userManager.CreateAsync(user, "Password1X");
        Assert.True(created.Succeeded, string.Join("; ", created.Errors.Select(error => error.Description)));

        var role = await userManager.AddToRoleAsync(user, SchoolOsRoles.Teacher);
        Assert.True(role.Succeeded, string.Join("; ", role.Errors.Select(error => error.Description)));

        var login = await client.PostAsJsonAsync("/api/auth/login", new { emailOrUserName = email, password = "Password1X" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var payload = await login.Content.ReadFromJsonAsync<LoginPayload>();
        Assert.NotNull(payload);
        return (payload!.AccessToken, user.Id);
    }

    private static async Task<StructureIds> CreateStructureAsync(HttpClient client)
    {
        var suffix = Random.Shared.Next(10000, 99999);

        var year = await client.PostAsJsonAsync("/api/academic-years", new
        {
            name = $"AY{suffix}",
            startDate = "2030-09-01",
            endDate = "2031-06-30"
        });
        Assert.Equal(HttpStatusCode.OK, year.StatusCode);
        var yearId = (await year.Content.ReadFromJsonAsync<IdPayload>())!.Id;

        var grade = await client.PostAsJsonAsync("/api/grade-levels", new
        {
            sequence = suffix,
            nameEn = $"Grade {suffix}",
            nameAr = $"Grade {suffix}"
        });
        Assert.Equal(HttpStatusCode.OK, grade.StatusCode);
        var gradeId = (await grade.Content.ReadFromJsonAsync<IdPayload>())!.Id;

        var section = await client.PostAsJsonAsync("/api/sections", new
        {
            academicYearId = yearId,
            gradeLevelId = gradeId,
            name = "A",
            capacity = 30
        });
        Assert.Equal(HttpStatusCode.OK, section.StatusCode);
        var sectionId = (await section.Content.ReadFromJsonAsync<IdPayload>())!.Id;

        return new StructureIds(yearId, gradeId, sectionId);
    }

    private sealed record IdPayload(Guid Id);

    private sealed record LoginPayload(string AccessToken);

    private sealed record StructureIds(Guid YearId, Guid GradeId, Guid SectionId);
}
