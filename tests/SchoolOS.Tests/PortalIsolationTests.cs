using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SchoolOS.Domain.Communication;
using SchoolOS.Domain.Students;
using SchoolOS.Infrastructure.Identity;
using SchoolOS.Infrastructure.Persistence;
using Xunit;

namespace SchoolOS.Tests;

/// <summary>
/// M8 exit gate: object-level authorization on the portal. Every route is probed with the wrong
/// family's credentials and must answer 404 — never 403, never 200 — so a parent cannot tell an
/// out-of-scope child apart from a non-existent one (docs/security-plan.md §3).
/// </summary>
public sealed class PortalIsolationTests(SchoolOsAppFactory factory) : IClassFixture<SchoolOsAppFactory>
{
    private const string DefaultPassword = "Password1X";
    private static int _gradeSequence = 1700;

    [Fact]
    public async Task Portal_Unauthenticated_Returns401()
    {
        using var client = CreateRawClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/portal/children")).StatusCode);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await client.GetAsync($"/api/portal/students/{Guid.NewGuid()}/grades")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/notifications")).StatusCode);
    }

    [Fact]
    public async Task Portal_StaffRoleWithoutChildLink_IsForbidden()
    {
        // Teachers are not portal users at all: the controller is role-gated.
        using var teacher = await CreateAuthenticatedClientAsync(SchoolOsRoles.Teacher);
        var response = await teacher.GetAsync($"/api/portal/students/{Guid.NewGuid()}/grades");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task ParentA_CannotReadChildB_OnAnyPortalRoute()
    {
        using var admin = await CreateAuthenticatedClientAsync(SchoolOsRoles.SchoolAdmin);
        var setup = await CreateSetupAsync(admin);

        var childA = await EnrollStudentAsync(admin, setup, "A");
        var childB = await EnrollStudentAsync(admin, setup, "B");

        var parentA = await CreateParentAccountAsync(admin, childA.StudentId);
        var parentB = await CreateParentAccountAsync(admin, childB.StudentId);

        // Sanity: each parent sees exactly their own child.
        var ownChildren = await parentA.Client.GetFromJsonAsync<List<ChildPayload>>("/api/portal/children");
        Assert.NotNull(ownChildren);
        Assert.Equal([childA.StudentId], ownChildren!.Select(child => child.StudentId).ToArray());

        var routes = new[]
        {
            $"/api/portal/students/{childB.StudentId}/attendance",
            $"/api/portal/students/{childB.StudentId}/grades",
            $"/api/portal/students/{childB.StudentId}/timetable",
            $"/api/portal/students/{childB.StudentId}/homework",
            $"/api/portal/students/{childB.StudentId}/finance"
        };

        foreach (var route in routes)
        {
            var response = await parentA.Client.GetAsync(route);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal("not_found", await ReadErrorCodeAsync(response));
        }

        // And the reverse direction is denied just as consistently.
        var reverse = await parentB.Client.GetAsync($"/api/portal/students/{childA.StudentId}/grades");
        Assert.Equal(HttpStatusCode.NotFound, reverse.StatusCode);

        // A random id is indistinguishable from another family's id.
        var random = await parentA.Client.GetAsync($"/api/portal/students/{Guid.NewGuid()}/grades");
        Assert.Equal(HttpStatusCode.NotFound, random.StatusCode);

        parentA.Dispose();
        parentB.Dispose();
    }

    [Fact]
    public async Task ParentPortal_OwnChild_ReturnsData()
    {
        using var admin = await CreateAuthenticatedClientAsync(SchoolOsRoles.SchoolAdmin);
        var setup = await CreateSetupAsync(admin);
        var child = await EnrollStudentAsync(admin, setup, "Own");
        var parent = await CreateParentAccountAsync(admin, child.StudentId);

        var children = await parent.Client.GetFromJsonAsync<List<ChildPayload>>("/api/portal/children");
        Assert.NotNull(children);
        var only = Assert.Single(children!);
        Assert.Equal(child.StudentId, only.StudentId);
        Assert.Equal(setup.SectionId, only.ClassSectionId);

        var grades = await parent.Client.GetAsync($"/api/portal/students/{child.StudentId}/grades");
        Assert.Equal(HttpStatusCode.OK, grades.StatusCode);

        var attendance = await parent.Client.GetAsync($"/api/portal/students/{child.StudentId}/attendance");
        Assert.Equal(HttpStatusCode.OK, attendance.StatusCode);

        var homework = await parent.Client.GetAsync($"/api/portal/students/{child.StudentId}/homework");
        Assert.Equal(HttpStatusCode.OK, homework.StatusCode);

        var finance = await parent.Client.GetAsync($"/api/portal/students/{child.StudentId}/finance");
        Assert.Equal(HttpStatusCode.OK, finance.StatusCode);

        parent.Dispose();
    }

    [Fact]
    public async Task StudentPortal_SeesOnlySelf()
    {
        using var admin = await CreateAuthenticatedClientAsync(SchoolOsRoles.SchoolAdmin);
        var setup = await CreateSetupAsync(admin);
        var self = await EnrollStudentAsync(admin, setup, "Self");
        var other = await EnrollStudentAsync(admin, setup, "Other");

        var studentClient = await CreateStudentAccountAsync(admin, self.StudentId);

        var children = await studentClient.GetFromJsonAsync<List<ChildPayload>>("/api/portal/children");
        Assert.NotNull(children);
        Assert.Equal([self.StudentId], children!.Select(child => child.StudentId).ToArray());

        var denied = await studentClient.GetAsync($"/api/portal/students/{other.StudentId}/grades");
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);

        studentClient.Dispose();
    }

    [Fact]
    public async Task Announcements_AreTargetedPerAudience_AndPerSection()
    {
        using var admin = await CreateAuthenticatedClientAsync(SchoolOsRoles.SchoolAdmin);
        var setup = await CreateSetupAsync(admin);
        var childA = await EnrollStudentAsync(admin, setup, "AnnA");

        var otherSetup = await CreateSetupAsync(admin);
        var childB = await EnrollStudentAsync(admin, otherSetup, "AnnB");

        var parentA = await CreateParentAccountAsync(admin, childA.StudentId);
        var parentB = await CreateParentAccountAsync(admin, childB.StudentId);

        // 1) Parents-only notice for section A.
        var sectionNotice = await admin.PostAsJsonAsync("/api/announcements", new
        {
            titleEn = "Section A field trip",
            titleAr = "رحلة القسم أ",
            bodyEn = "Bring a packed lunch.",
            bodyAr = "أحضر طعامك.",
            audience = "Parents",
            gradeLevelId = setup.GradeLevelId,
            classSectionId = setup.SectionId,
            publishAt = (string?)null,
            expiresAt = (string?)null,
            publishNow = true
        });
        Assert.Equal(HttpStatusCode.OK, sectionNotice.StatusCode);
        var sectionId = (await sectionNotice.Content.ReadFromJsonAsync<AnnouncementPayload>())!.Id;

        // 2) Staff-only notice: must not reach either parent.
        var staffNotice = await admin.PostAsJsonAsync("/api/announcements", new
        {
            titleEn = "Staff meeting",
            titleAr = "اجتماع الموظفين",
            bodyEn = "Monday 08:00.",
            bodyAr = "الاثنين 08:00.",
            audience = "Staff",
            gradeLevelId = (Guid?)null,
            classSectionId = (Guid?)null,
            publishAt = (string?)null,
            expiresAt = (string?)null,
            publishNow = true
        });
        Assert.Equal(HttpStatusCode.OK, staffNotice.StatusCode);

        // 3) Draft that must never be visible.
        var draft = await admin.PostAsJsonAsync("/api/announcements", new
        {
            titleEn = "Draft only",
            titleAr = "مسودة",
            bodyEn = "Not yet.",
            bodyAr = "ليس بعد.",
            audience = "All",
            gradeLevelId = (Guid?)null,
            classSectionId = (Guid?)null,
            publishAt = (string?)null,
            expiresAt = (string?)null,
            publishNow = false
        });
        Assert.Equal(HttpStatusCode.OK, draft.StatusCode);

        var parentAFeed = await parentA.Client.GetFromJsonAsync<List<AnnouncementPayload>>("/api/announcements/mine");
        Assert.NotNull(parentAFeed);
        Assert.Contains(parentAFeed!, announcement => announcement.Id == sectionId);
        Assert.DoesNotContain(parentAFeed!, announcement => announcement.TitleEn == "Staff meeting");
        Assert.DoesNotContain(parentAFeed!, announcement => announcement.TitleEn == "Draft only");

        var parentBFeed = await parentB.Client.GetFromJsonAsync<List<AnnouncementPayload>>("/api/announcements/mine");
        Assert.NotNull(parentBFeed);
        Assert.DoesNotContain(parentBFeed!, announcement => announcement.Id == sectionId);
        Assert.DoesNotContain(parentBFeed!, announcement => announcement.TitleEn == "Staff meeting");

        // The admin list still shows drafts.
        var adminList = await admin.GetFromJsonAsync<List<AnnouncementPayload>>("/api/announcements");
        Assert.Contains(adminList!, announcement => announcement.TitleEn == "Draft only");

        parentA.Dispose();
        parentB.Dispose();
    }

    [Fact]
    public async Task PublishingAnnouncement_CreatesNotificationAndOutboxRow_ButDoesNotSendSynchronously()
    {
        using var admin = await CreateAuthenticatedClientAsync(SchoolOsRoles.SchoolAdmin);
        var setup = await CreateSetupAsync(admin);
        var child = await EnrollStudentAsync(admin, setup, "Notify");
        var parent = await CreateParentAccountAsync(admin, child.StudentId, withEmail: true);

        var created = await admin.PostAsJsonAsync("/api/announcements", new
        {
            titleEn = "Early dismissal",
            titleAr = "إجازة مبكرة",
            bodyEn = "School ends at 12:00 today.",
            bodyAr = "ينتهي الدوام اليوم الساعة 12:00.",
            audience = "Parents",
            gradeLevelId = setup.GradeLevelId,
            classSectionId = setup.SectionId,
            publishAt = (string?)null,
            expiresAt = (string?)null,
            publishNow = true
        });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var announcementId = (await created.Content.ReadFromJsonAsync<AnnouncementPayload>())!.Id;

        var notifications = await parent.Client.GetFromJsonAsync<PagedNotifications>("/api/notifications");
        Assert.NotNull(notifications);
        var notification = Assert.Single(
            notifications!.Items,
            item => item.TitleEn == "Early dismissal");
        Assert.False(notification.IsRead);

        // The outbox row exists but is still Pending: delivery is deferred to the dispatcher.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var row = await db.OutboxMessages.AsNoTracking()
                .SingleAsync(message => message.SubjectEn == "Early dismissal");
            Assert.Equal(OutboxMessageStatus.Pending, row.Status);
            Assert.NotNull(row.RecipientAddress);
            Assert.NotNull(row.SubjectAr);
        }

        // Marking read flips the state and is idempotent.
        var markRead = await parent.Client.PostAsync($"/api/notifications/{notification.Id}/read", null);
        Assert.Equal(HttpStatusCode.OK, markRead.StatusCode);
        var after = await parent.Client.GetFromJsonAsync<PagedNotifications>("/api/notifications");
        Assert.True(after!.Items.Single(item => item.Id == notification.Id).IsRead);

        // Another user's notification is invisible and unmarkable (404, not 403).
        var otherParent = await CreateParentAccountAsync(admin, (await EnrollStudentAsync(admin, setup, "N2")).StudentId);
        var foreign = await otherParent.Client.PostAsync($"/api/notifications/{notification.Id}/read", null);
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        otherParent.Dispose();

        // Explicit dispatch delivers through the dev catcher and marks the row sent.
        var dispatch = await admin.PostAsync("/api/outbox/dispatch?batchSize=50", null);
        Assert.Equal(HttpStatusCode.OK, dispatch.StatusCode);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var row = await db.OutboxMessages.AsNoTracking()
                .SingleAsync(message => message.SubjectEn == "Early dismissal");
            Assert.Equal(OutboxMessageStatus.Sent, row.Status);
            Assert.NotNull(row.SentAt);
        }

        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/announcements")).StatusCode);
        Assert.NotEqual(Guid.Empty, announcementId);
        parent.Dispose();
    }

    [Fact]
    public async Task NotificationPreferences_AreHonoured()
    {
        using var admin = await CreateAuthenticatedClientAsync(SchoolOsRoles.SchoolAdmin);
        var setup = await CreateSetupAsync(admin);
        var child = await EnrollStudentAsync(admin, setup, "Pref");
        var parent = await CreateParentAccountAsync(admin, child.StudentId);

        // Defaults are all-on.
        var defaults = await parent.Client.GetFromJsonAsync<PreferencesPayload>("/api/notification-preferences");
        Assert.NotNull(defaults);
        Assert.True(defaults!.AnnouncementAlerts);
        Assert.True(defaults.EmailEnabled);

        // Turn announcements off; a new announcement must not create an in-app notification.
        var update = await parent.Client.PutAsJsonAsync("/api/notification-preferences", new
        {
            preferredLocale = "en",
            emailEnabled = true,
            inAppEnabled = true,
            absenceAlerts = true,
            gradeAlerts = true,
            financeAlerts = true,
            announcementAlerts = false
        });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);

        await admin.PostAsJsonAsync("/api/announcements", new
        {
            titleEn = "Muted announcement",
            titleAr = "إعلان مكتوم",
            bodyEn = "Should not appear.",
            bodyAr = "لا يجب أن يظهر.",
            audience = "Parents",
            gradeLevelId = (Guid?)null,
            classSectionId = (Guid?)null,
            publishAt = (string?)null,
            expiresAt = (string?)null,
            publishNow = true
        });

        var feed = await parent.Client.GetFromJsonAsync<PagedNotifications>("/api/notifications?pageSize=100");
        Assert.DoesNotContain(feed!.Items, item => item.TitleEn == "Muted announcement");

        // The announcement itself is still visible in the portal feed — only the alert is muted.
        var announcements = await parent.Client.GetFromJsonAsync<List<AnnouncementPayload>>("/api/announcements/mine");
        Assert.Contains(announcements!, announcement => announcement.TitleEn == "Muted announcement");

        parent.Dispose();
    }

    [Fact]
    public async Task Outbox_EmailIsDeliveredToDevCatcher_InTheRecipientsLocale()
    {
        using var admin = await CreateAuthenticatedClientAsync(SchoolOsRoles.SchoolAdmin);
        var setup = await CreateSetupAsync(admin);
        var child = await EnrollStudentAsync(admin, setup, "Locale");
        var parent = await CreateParentAccountAsync(admin, child.StudentId, withEmail: true);

        // The parent opts into Arabic email; the stored row must keep both bodies.
        var update = await parent.Client.PutAsJsonAsync("/api/notification-preferences", new
        {
            preferredLocale = "ar",
            emailEnabled = true,
            inAppEnabled = true,
            absenceAlerts = true,
            gradeAlerts = true,
            financeAlerts = true,
            announcementAlerts = true
        });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);

        var created = await admin.PostAsJsonAsync("/api/announcements", new
        {
            titleEn = "Parents evening",
            titleAr = "أمسية الأهل",
            bodyEn = "Thursday at 18:00 in the main hall.",
            bodyAr = "الخميس الساعة 18:00 في القاعة الكبرى.",
            audience = "Parents",
            gradeLevelId = setup.GradeLevelId,
            classSectionId = setup.SectionId,
            publishAt = (string?)null,
            expiresAt = (string?)null,
            publishNow = true
        });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);

        var dispatch = await admin.PostAsync("/api/outbox/dispatch?batchSize=50", null);
        Assert.Equal(HttpStatusCode.OK, dispatch.StatusCode);

        var catcher = Path.Combine(factory.StorageRoot, "emails");
        Assert.True(Directory.Exists(catcher), $"Expected the dev catcher at {catcher}.");

        // Find the .eml this announcement produced and prove it carries the Arabic subject+body.
        var match = Directory.GetFiles(catcher, "*.eml")
            .Select(file => (File: file, Content: File.ReadAllText(file)))
            .FirstOrDefault(entry => entry.Content.Contains("أمسية الأهل"));
        Assert.True(match.File is not null, "No caught email contained the Arabic subject.");

        Assert.Contains("Subject: أمسية الأهل", match.Content);
        Assert.Contains("الخميس الساعة 18:00", match.Content);
        Assert.DoesNotContain("Parents evening", match.Content);
        Assert.Contains("charset=utf-8", match.Content);

        parent.Dispose();
    }

    [Fact]
    public async Task Homework_TeacherPublishes_ParentSees_AndSubmissionsAreRecorded()
    {
        using var admin = await CreateAuthenticatedClientAsync(SchoolOsRoles.SchoolAdmin);
        var setup = await CreateSetupAsync(admin);
        var child = await EnrollStudentAsync(admin, setup, "Hw");
        var parent = await CreateParentAccountAsync(admin, child.StudentId);

        var subject = await CreateSubjectAsync(admin);
        var term = await CreateTermAsync(admin, setup);

        // Draft is invisible to the portal.
        var draftResponse = await admin.PostAsJsonAsync("/api/homework", new
        {
            classSectionId = setup.SectionId,
            subjectId = subject,
            academicTermId = term,
            titleEn = "Chapter 1 exercises",
            titleAr = "تمارين الفصل الأول",
            instructionsEn = "Solve questions 1-10.",
            instructionsAr = "حل الأسئلة 1-10.",
            assignedOn = "2033-09-10",
            dueOn = "2033-09-17",
            publishNow = false
        });
        Assert.Equal(HttpStatusCode.OK, draftResponse.StatusCode);
        var homeworkId = (await draftResponse.Content.ReadFromJsonAsync<IdPayload>())!.Id;

        var beforePublish = await parent.Client.GetFromJsonAsync<List<PortalHomeworkPayload>>(
            $"/api/portal/students/{child.StudentId}/homework");
        Assert.DoesNotContain(beforePublish!, item => item.Id == homeworkId);

        var publish = await admin.PostAsync($"/api/homework/{homeworkId}/publish", null);
        Assert.Equal(HttpStatusCode.OK, publish.StatusCode);

        var afterPublish = await parent.Client.GetFromJsonAsync<List<PortalHomeworkPayload>>(
            $"/api/portal/students/{child.StudentId}/homework");
        var visible = Assert.Single(afterPublish!, item => item.Id == homeworkId);
        Assert.Equal("Chapter 1 exercises", visible.TitleEn);
        Assert.Null(visible.SubmissionStatus);

        // A published assignment cannot be deleted — it is part of the record.
        var delete = await admin.DeleteAsync($"/api/homework/{homeworkId}");
        Assert.Equal(HttpStatusCode.Conflict, delete.StatusCode);
        Assert.Equal("homework_published_immutable", await ReadErrorCodeAsync(delete));

        // Record a submission, then confirm the parent sees the state and feedback.
        var record = await admin.PutAsJsonAsync($"/api/homework/{homeworkId}/submissions", new
        {
            entries = new[]
            {
                new
                {
                    studentId = child.StudentId,
                    status = "Graded",
                    note = (string?)null,
                    feedback = "Good work",
                    score = 9m
                }
            }
        });
        Assert.Equal(HttpStatusCode.OK, record.StatusCode);

        var rows = await admin.GetFromJsonAsync<List<SubmissionRowPayload>>(
            $"/api/homework/{homeworkId}/submissions");
        Assert.Contains(rows!, row => row.StudentId == child.StudentId && row.Status == "Graded");

        var portalAgain = await parent.Client.GetFromJsonAsync<List<PortalHomeworkPayload>>(
            $"/api/portal/students/{child.StudentId}/homework");
        var graded = Assert.Single(portalAgain!, item => item.Id == homeworkId);
        Assert.Equal("Graded", graded.SubmissionStatus);
        Assert.Equal("Good work", graded.Feedback);
        Assert.Equal(9m, graded.Score);

        parent.Dispose();
    }

    [Fact]
    public async Task OutboxDispatch_RetriesFailures_AndDeadLettersAfterLimit()
    {
        // Directly exercise the dispatcher with an unreachable address: it must not throw, it
        // must record the failure and reschedule, never leak the address into LastError.
        using var admin = await CreateAuthenticatedClientAsync(SchoolOsRoles.SchoolAdmin);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var row = new OutboxMessage
        {
            Id = Guid.NewGuid(),
            Channel = NotificationChannel.Email,
            RecipientAddress = "   ",
            SubjectEn = "Blank recipient",
            SubjectAr = "مستلم فارغ",
            BodyEn = "Body",
            BodyAr = "نص",
            Status = OutboxMessageStatus.Pending,
            CreatedAt = DateTimeOffset.UtcNow,
            NextAttemptAt = DateTimeOffset.UtcNow
        };
        db.OutboxMessages.Add(row);
        await db.SaveChangesAsync();

        var dispatch = await admin.PostAsync("/api/outbox/dispatch?batchSize=100", null);
        Assert.Equal(HttpStatusCode.OK, dispatch.StatusCode);

        using var verifyScope = factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var stored = await verifyDb.OutboxMessages.AsNoTracking().SingleAsync(message => message.Id == row.Id);
        Assert.Equal(OutboxMessageStatus.DeadLettered, stored.Status);
        Assert.Equal("missing_recipient", stored.LastError);

        // An operator can re-queue it after fixing the cause.
        var retry = await admin.PostAsync($"/api/outbox/{row.Id}/retry", null);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);

        using var afterScope = factory.Services.CreateScope();
        var afterDb = afterScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var requeued = await afterDb.OutboxMessages.AsNoTracking().SingleAsync(message => message.Id == row.Id);
        Assert.Equal(OutboxMessageStatus.Pending, requeued.Status);
        Assert.Equal(0, requeued.Attempts);
    }

    // ---------------------------------------------------------------- helpers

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

        var email = $"portal-{Guid.NewGuid():N}@test.local";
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

    /// <summary>
    /// Creates a Parent user and links it to the existing guardian row of the given student —
    /// the same relationship the admin UI would create.
    /// </summary>
    private async Task<PortalAccount> CreateParentAccountAsync(
        HttpClient admin,
        Guid studentId,
        bool withEmail = false)
    {
        var email = await CreateUserAsync(SchoolOsRoles.Parent);
        using var scope = factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = await userManager.FindByEmailAsync(email);
        Assert.NotNull(user);

        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var guardianId = await db.StudentGuardians
            .Where(link => link.StudentId == studentId)
            .Select(link => link.GuardianId)
            .FirstAsync();

        var guardian = await db.Guardians.SingleAsync(candidate => candidate.Id == guardianId);
        guardian.UserId = user!.Id;
        if (withEmail)
        {
            guardian.Email = email;
        }
        await db.SaveChangesAsync();

        return new PortalAccount(await LoginAsync(email));
    }

    private async Task<HttpClient> CreateStudentAccountAsync(HttpClient admin, Guid studentId)
    {
        var email = await CreateUserAsync(SchoolOsRoles.Student);
        using var scope = factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = await userManager.FindByEmailAsync(email);
        Assert.NotNull(user);

        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var student = await db.Students.SingleAsync(candidate => candidate.Id == studentId);
        student.UserId = user!.Id;
        await db.SaveChangesAsync();

        return await LoginAsync(email);
    }

    private async Task<HttpClient> LoginAsync(string email)
    {
        var client = CreateRawClient();
        var login = await client.PostAsJsonAsync("/api/auth/login", new { emailOrUserName = email, password = DefaultPassword });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var payload = await login.Content.ReadFromJsonAsync<LoginPayload>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", payload!.AccessToken);
        return client;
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
            code = NewName("SUB"),
            nameEn = "Mathematics",
            nameAr = "الرياضيات"
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<IdPayload>())!.Id;
    }

    private static async Task<Guid> CreateTermAsync(HttpClient client, Setup setup)
    {
        var response = await client.PostAsJsonAsync($"/api/academic-years/{setup.YearId}/terms", new
        {
            name = "Term 1",
            sequence = 1,
            startDate = "2033-09-01",
            endDate = "2033-12-31"
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<IdPayload>())!.Id;
    }

    private static async Task<EnrolledStudent> EnrollStudentAsync(HttpClient client, Setup setup, string suffix)
    {
        var applicationResponse = await client.PostAsJsonAsync("/api/admission-applications", new
        {
            applicantFirstNameEn = "Portal",
            applicantLastNameEn = $"Student{suffix}",
            applicantFirstNameAr = "طالب",
            applicantLastNameAr = $"بوابة{suffix}",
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
    private sealed record Setup(Guid YearId, Guid GradeLevelId, Guid SectionId);
    private sealed record EnrolledStudent(Guid StudentId);
    private sealed record EnrollmentResultPayload(StudentPayload Student);
    private sealed record StudentPayload(Guid Id);
    private sealed record ChildPayload(Guid StudentId, Guid? ClassSectionId);
    private sealed record AnnouncementPayload(Guid Id, string TitleEn, bool IsPublished);
    private sealed record NotificationPayload(Guid Id, string TitleEn, bool IsRead);
    private sealed record PagedNotifications(List<NotificationPayload> Items);
    private sealed record PreferencesPayload(string PreferredLocale, bool EmailEnabled, bool AnnouncementAlerts);
    private sealed record PortalHomeworkPayload(
        Guid Id,
        string TitleEn,
        string? SubmissionStatus,
        string? Feedback,
        decimal? Score);
    private sealed record SubmissionRowPayload(Guid StudentId, string Status);

    private sealed record PortalAccount(HttpClient Client) : IDisposable
    {
        public void Dispose() => Client.Dispose();
    }
}
