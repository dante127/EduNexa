using Microsoft.EntityFrameworkCore;
using SchoolOS.Domain.Academics;
using SchoolOS.Domain.Attendance;
using SchoolOS.Domain.Finance;
using SchoolOS.Domain.Audit;
using SchoolOS.Domain.Communication;
using SchoolOS.Domain.Learning;
using SchoolOS.Domain.Staff;
using SchoolOS.Domain.Structure;
using SchoolOS.Domain.Students;

namespace SchoolOS.Application.Common;

/// <summary>
/// Application-layer view of the persistence context (implemented by the Infrastructure
/// <c>AppDbContext</c>). Handlers depend on this contract instead of the concrete context,
/// keeping module dependencies pointing inward (docs/architecture.md §2).
/// </summary>
public interface IAppDbContext
{
    DbSet<AcademicYear> AcademicYears { get; }

    DbSet<AcademicTerm> AcademicTerms { get; }

    DbSet<GradeLevel> GradeLevels { get; }

    DbSet<ClassSection> ClassSections { get; }

    DbSet<Subject> Subjects { get; }

    DbSet<Classroom> Classrooms { get; }

    DbSet<TimetableSlot> TimetableSlots { get; }

    DbSet<School> Schools { get; }

    DbSet<Student> Students { get; }

    DbSet<Guardian> Guardians { get; }

    DbSet<StudentGuardian> StudentGuardians { get; }

    DbSet<Enrollment> Enrollments { get; }

    DbSet<AdmissionApplication> AdmissionApplications { get; }

    DbSet<StudentNumberCounter> StudentNumberCounters { get; }

    DbSet<StudentDocument> StudentDocuments { get; }

    DbSet<StaffMember> StaffMembers { get; }

    DbSet<TeacherAssignment> TeacherAssignments { get; }

    DbSet<AuditLogEntry> AuditLogs { get; }

    DbSet<AttendanceSession> AttendanceSessions { get; }

    DbSet<AttendanceRecord> AttendanceRecords { get; }

    DbSet<StaffAttendanceRecord> StaffAttendanceRecords { get; }

    DbSet<GradingPolicy> GradingPolicies { get; }

    DbSet<Assessment> Assessments { get; }

    DbSet<AssessmentComponent> AssessmentComponents { get; }

    DbSet<Grade> Grades { get; }

    DbSet<GradeChange> GradeChanges { get; }

    DbSet<TermSubjectResult> TermSubjectResults { get; }

    DbSet<ReportCard> ReportCards { get; }

    DbSet<FeeStructure> FeeStructures { get; }

    DbSet<DiscountGrant> DiscountGrants { get; }

    DbSet<StudentInvoice> StudentInvoices { get; }

    DbSet<InvoiceLine> InvoiceLines { get; }

    DbSet<Installment> Installments { get; }

    DbSet<Payment> Payments { get; }

    DbSet<PaymentAllocation> PaymentAllocations { get; }

    DbSet<Refund> Refunds { get; }

    DbSet<HomeworkAssignment> HomeworkAssignments { get; }

    DbSet<HomeworkSubmission> HomeworkSubmissions { get; }

    DbSet<Announcement> Announcements { get; }

    DbSet<Notification> Notifications { get; }

    DbSet<NotificationPreference> NotificationPreferences { get; }

    DbSet<OutboxMessage> OutboxMessages { get; }

    Task<int> NextStudentNumberAsync(int year, CancellationToken cancellationToken = default);

    Task<long> NextEmployeeNumberAsync(CancellationToken cancellationToken = default);

    Task<long> NextInvoiceNumberAsync(int year, CancellationToken cancellationToken = default);

    Task<long> NextPaymentReferenceAsync(CancellationToken cancellationToken = default);

    Task<bool> UserExistsAsync(Guid userId, CancellationToken cancellationToken = default);

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Runs <paramref name="operation"/> inside one database transaction, committing only if
    /// it completes. Multi-write use cases (admission enrollment, number allocation under a
    /// row lock) rely on this so a failure cannot leave partial data behind
    /// (docs/architecture.md §4).
    /// </summary>
    Task<T> ExecuteInTransactionAsync<T>(
        Func<CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken = default);
}
