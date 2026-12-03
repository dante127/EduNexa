using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using SchoolOS.Application.Common;
using SchoolOS.Domain.Academics;
using SchoolOS.Domain.Attendance;
using SchoolOS.Domain.Finance;
using SchoolOS.Domain.Audit;
using SchoolOS.Domain.Communication;
using SchoolOS.Domain.Learning;
using SchoolOS.Domain.Staff;
using SchoolOS.Domain.Structure;
using SchoolOS.Domain.Students;
using SchoolOS.Infrastructure.Identity;

namespace SchoolOS.Infrastructure.Persistence;

/// <summary>
/// Single EF Core context for the modular monolith. Modules own their entities and are
/// grouped by PostgreSQL schema (see docs/database-design.md); entity sets are added
/// module by module during Phase 2+. Identity tables live in the "identity" schema
/// with snake_case names (custom-mapped; no AspNet* names).
/// </summary>
public sealed class AppDbContext(
    DbContextOptions<AppDbContext> options,
    IAuditContext? auditContext = null) : IdentityDbContext<AppUser, AppRole, Guid>(options), IAppDbContext
{
    public DbSet<Permission> Permissions => Set<Permission>();

    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();

    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    public DbSet<School> Schools => Set<School>();

    public DbSet<AcademicYear> AcademicYears => Set<AcademicYear>();

    public DbSet<AcademicTerm> AcademicTerms => Set<AcademicTerm>();

    public DbSet<GradeLevel> GradeLevels => Set<GradeLevel>();

    public DbSet<ClassSection> ClassSections => Set<ClassSection>();

    public DbSet<Subject> Subjects => Set<Subject>();

    public DbSet<Classroom> Classrooms => Set<Classroom>();

    public DbSet<TimetableSlot> TimetableSlots => Set<TimetableSlot>();

    public DbSet<Student> Students => Set<Student>();

    public DbSet<Guardian> Guardians => Set<Guardian>();

    public DbSet<StudentGuardian> StudentGuardians => Set<StudentGuardian>();

    public DbSet<Enrollment> Enrollments => Set<Enrollment>();

    public DbSet<AdmissionApplication> AdmissionApplications => Set<AdmissionApplication>();

    public DbSet<StudentNumberCounter> StudentNumberCounters => Set<StudentNumberCounter>();

    public DbSet<StudentDocument> StudentDocuments => Set<StudentDocument>();

    public DbSet<StaffMember> StaffMembers => Set<StaffMember>();

    public DbSet<TeacherAssignment> TeacherAssignments => Set<TeacherAssignment>();

    public DbSet<AuditLogEntry> AuditLogs => Set<AuditLogEntry>();

    public DbSet<AttendanceSession> AttendanceSessions => Set<AttendanceSession>();

    public DbSet<AttendanceRecord> AttendanceRecords => Set<AttendanceRecord>();

    public DbSet<StaffAttendanceRecord> StaffAttendanceRecords => Set<StaffAttendanceRecord>();

    public DbSet<GradingPolicy> GradingPolicies => Set<GradingPolicy>();

    public DbSet<Assessment> Assessments => Set<Assessment>();

    public DbSet<AssessmentComponent> AssessmentComponents => Set<AssessmentComponent>();

    public DbSet<Grade> Grades => Set<Grade>();

    public DbSet<GradeChange> GradeChanges => Set<GradeChange>();

    public DbSet<TermSubjectResult> TermSubjectResults => Set<TermSubjectResult>();

    public DbSet<ReportCard> ReportCards => Set<ReportCard>();

    public DbSet<FeeStructure> FeeStructures => Set<FeeStructure>();

    public DbSet<DiscountGrant> DiscountGrants => Set<DiscountGrant>();

    public DbSet<StudentInvoice> StudentInvoices => Set<StudentInvoice>();

    public DbSet<InvoiceLine> InvoiceLines => Set<InvoiceLine>();

    public DbSet<Installment> Installments => Set<Installment>();

    public DbSet<Payment> Payments => Set<Payment>();

    public DbSet<PaymentAllocation> PaymentAllocations => Set<PaymentAllocation>();

    public DbSet<Refund> Refunds => Set<Refund>();

    public DbSet<HomeworkAssignment> HomeworkAssignments => Set<HomeworkAssignment>();

    public DbSet<HomeworkSubmission> HomeworkSubmissions => Set<HomeworkSubmission>();

    public DbSet<Announcement> Announcements => Set<Announcement>();

    public DbSet<Notification> Notifications => Set<Notification>();

    public DbSet<NotificationPreference> NotificationPreferences => Set<NotificationPreference>();

    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    /// <summary>
    /// Writes one append-only audit entry per tracked change, in the same transaction as the
    /// change itself (docs/security-plan.md §9). Callers cannot opt out, so a new use case
    /// cannot silently skip auditing.
    /// </summary>
    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        var entries = AuditWriter.Collect(this, auditContext ?? new NullAuditContext(), DateTimeOffset.UtcNow);
        if (entries.Count > 0)
        {
            AuditLogs.AddRange(entries);
        }

        return await base.SaveChangesAsync(cancellationToken);
    }

    public async Task<int> NextStudentNumberAsync(int year, CancellationToken cancellationToken = default)
    {
        // Single atomic upsert: insert the counter row on first use, otherwise increment it.
        // ON CONFLICT DO UPDATE takes a row lock, so concurrent enrollments serialize and
        // never receive the same number. A plain SELECT ... FOR UPDATE followed by an INSERT
        // would race on the first enrollment of a year, and a duplicate-key error would
        // abort the surrounding transaction (so it cannot be caught and retried).
        // SingleAsync composes over the raw SQL, which EF Core rejects for non-composable
        // statements such as INSERT ... RETURNING. Materialize first, then select in memory.
        var numbers = await Database
            .SqlQuery<int>($"""
                INSERT INTO students.student_number_counters (year, last_number)
                VALUES ({year}, 1)
                ON CONFLICT (year)
                DO UPDATE SET last_number = students.student_number_counters.last_number + 1
                RETURNING last_number AS "Value"
                """)
            .ToListAsync(cancellationToken);

        return numbers.Single();
    }

    public async Task<long> NextEmployeeNumberAsync(CancellationToken cancellationToken = default)
    {
        // Sequence-backed allocation (staff.employee_number_seq); gaps are acceptable
        // (docs/database-design.md).
        return await Database
            .SqlQueryRaw<long>("SELECT nextval('staff.employee_number_seq') AS \"Value\"")
            .SingleAsync(cancellationToken);
    }

    public async Task<long> NextInvoiceNumberAsync(int year, CancellationToken cancellationToken = default)
    {
        // Same atomic-upsert pattern as student numbers: concurrent issues serialize on the
        // counter row and never collide on INV-YYYY-NNNNNN (docs/database-design.md §8).
        var numbers = await Database
            .SqlQuery<long>($"""
                INSERT INTO finance.invoice_number_counters (year, last_number)
                VALUES ({year}, 1)
                ON CONFLICT (year)
                DO UPDATE SET last_number = finance.invoice_number_counters.last_number + 1
                RETURNING last_number AS "Value"
                """)
            .ToListAsync(cancellationToken);

        return numbers.Single();
    }

    public async Task<long> NextPaymentReferenceAsync(CancellationToken cancellationToken = default) =>
        await Database
            .SqlQueryRaw<long>("SELECT nextval('finance.payment_reference_seq') AS \"Value\"")
            .SingleAsync(cancellationToken);

    public Task<bool> UserExistsAsync(Guid userId, CancellationToken cancellationToken = default) =>
        Users.AnyAsync(user => user.Id == userId, cancellationToken);

    public async Task<T> ExecuteInTransactionAsync<T>(
        Func<CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken = default)
    {
        // A transaction may already be ambient (e.g. a caller composing use cases);
        // in that case the outermost owner commits.
        if (Database.CurrentTransaction is not null)
        {
            return await operation(cancellationToken);
        }

        await using var transaction = await Database.BeginTransactionAsync(cancellationToken);
        var result = await operation(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        ConfigureIdentityTables(builder);
        ConfigureAccessControl(builder);
        ConfigureRefreshTokens(builder);

        builder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
    }

    private static void ConfigureIdentityTables(ModelBuilder builder)
    {
        builder.Entity<AppUser>(entity =>
        {
            entity.ToTable("users", AppModuleSchemas.Identity, table =>
            {
                table.HasCheckConstraint("ck_users_status", "status IN ('Invited', 'Active', 'Deactivated')");
                table.HasCheckConstraint("ck_users_preferred_language", "preferred_language IN ('en', 'ar')");
            });

            entity.Property(u => u.Status).HasMaxLength(20).HasDefaultValue(UserStatuses.Active);
            entity.Property(u => u.PreferredLanguage).HasMaxLength(5).HasDefaultValue("en");
        });

        builder.Entity<AppRole>().ToTable("roles", AppModuleSchemas.Identity);
        builder.Entity<IdentityUserRole<Guid>>().ToTable("user_roles", AppModuleSchemas.Identity);
        builder.Entity<IdentityUserClaim<Guid>>().ToTable("user_claims", AppModuleSchemas.Identity);
        builder.Entity<IdentityRoleClaim<Guid>>().ToTable("role_claims", AppModuleSchemas.Identity);
        builder.Entity<IdentityUserLogin<Guid>>().ToTable("user_logins", AppModuleSchemas.Identity);
        builder.Entity<IdentityUserToken<Guid>>().ToTable("user_tokens", AppModuleSchemas.Identity);
    }

    private static void ConfigureAccessControl(ModelBuilder builder)
    {
        builder.Entity<Permission>(entity =>
        {
            entity.ToTable("permissions", AppModuleSchemas.Identity);
            entity.HasKey(p => p.Id);
            entity.Property(p => p.Code).HasMaxLength(100).IsRequired();
            entity.HasIndex(p => p.Code).IsUnique();
            entity.Property(p => p.Module).HasMaxLength(50).IsRequired();
            entity.Property(p => p.Description).HasMaxLength(300);
        });

        builder.Entity<RolePermission>(entity =>
        {
            entity.ToTable("role_permissions", AppModuleSchemas.Identity);
            entity.HasKey(rp => new { rp.RoleId, rp.PermissionId });
            entity.HasOne<AppRole>().WithMany().HasForeignKey(rp => rp.RoleId);
            entity.HasOne<Permission>().WithMany().HasForeignKey(rp => rp.PermissionId);
        });

        SeedAccessControl(builder);
    }

    private static void SeedAccessControl(ModelBuilder builder)
    {
        builder.Entity<AppRole>().HasData(SchoolOsRoles.All.Select(role => new AppRole
        {
            Id = SchoolOsIdentityIds.Role(role),
            Name = role,
            NormalizedName = role.ToUpperInvariant(),
            ConcurrencyStamp = SchoolOsIdentityIds.Role(role).ToString()
        }));

        builder.Entity<Permission>().HasData(SchoolOsPermissions.All.Select(permission => new Permission
        {
            Id = SchoolOsIdentityIds.Permission(permission.Code),
            Code = permission.Code,
            Module = permission.Module
        }));

        builder.Entity<RolePermission>().HasData(SchoolOsPermissions.DefaultRolePermissions
            .SelectMany(pair => pair.Value.Select(code => new RolePermission
            {
                RoleId = SchoolOsIdentityIds.Role(pair.Key),
                PermissionId = SchoolOsIdentityIds.Permission(code)
            })));
    }

    private static void ConfigureRefreshTokens(ModelBuilder builder)
    {
        builder.Entity<RefreshToken>(entity =>
        {
            entity.ToTable("refresh_tokens", AppModuleSchemas.Identity);
            entity.HasKey(t => t.Id);
            entity.Property(t => t.TokenHash).HasMaxLength(128).IsRequired();
            entity.HasIndex(t => t.TokenHash).IsUnique();
            entity.Property(t => t.UserAgent).HasMaxLength(512);
            entity.HasIndex(t => t.UserId)
                .HasDatabaseName("ix_refresh_tokens_user_active")
                .HasFilter("revoked_at IS NULL");

            entity.HasOne<AppUser>()
                .WithMany()
                .HasForeignKey(t => t.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne<RefreshToken>()
                .WithMany()
                .HasForeignKey(t => t.ReplacedById)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }
}
