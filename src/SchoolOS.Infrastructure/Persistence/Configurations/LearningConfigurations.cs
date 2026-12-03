using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SchoolOS.Domain.Learning;

namespace SchoolOS.Infrastructure.Persistence.Configurations;

public sealed class HomeworkAssignmentConfiguration : IEntityTypeConfiguration<HomeworkAssignment>
{
    public void Configure(EntityTypeBuilder<HomeworkAssignment> builder)
    {
        builder.ToTable("homework_assignments", AppModuleSchemas.Learning, table =>
            table.HasCheckConstraint("ck_homework_due_after_assigned", "due_on >= assigned_on"));

        builder.HasKey(assignment => assignment.Id);
        builder.Property(assignment => assignment.TitleEn).HasMaxLength(200).IsRequired();
        builder.Property(assignment => assignment.TitleAr).HasMaxLength(200).IsRequired();
        builder.Property(assignment => assignment.InstructionsEn).HasMaxLength(4000).IsRequired();
        builder.Property(assignment => assignment.InstructionsAr).HasMaxLength(4000).IsRequired();

        builder.HasIndex(assignment => new { assignment.ClassSectionId, assignment.DueOn })
            .HasDatabaseName("ix_homework_section_due");

        builder.HasOne<Domain.Structure.ClassSection>()
            .WithMany()
            .HasForeignKey(assignment => assignment.ClassSectionId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Domain.Structure.Subject>()
            .WithMany()
            .HasForeignKey(assignment => assignment.SubjectId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Domain.Structure.AcademicTerm>()
            .WithMany()
            .HasForeignKey(assignment => assignment.AcademicTermId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class HomeworkSubmissionConfiguration : IEntityTypeConfiguration<HomeworkSubmission>
{
    public void Configure(EntityTypeBuilder<HomeworkSubmission> builder)
    {
        builder.ToTable("homework_submissions", AppModuleSchemas.Learning, table =>
            table.HasCheckConstraint(
                "ck_homework_submissions_status",
                "status IN ('Submitted', 'Late', 'Missing', 'Graded')"));

        builder.HasKey(submission => submission.Id);
        builder.Property(submission => submission.Status).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(submission => submission.Note).HasMaxLength(2000);
        builder.Property(submission => submission.Feedback).HasMaxLength(2000);
        builder.Property(submission => submission.Score).HasPrecision(6, 2);

        builder.HasIndex(submission => new { submission.HomeworkAssignmentId, submission.StudentId })
            .IsUnique()
            .HasDatabaseName("ux_homework_submissions");
        builder.HasIndex(submission => submission.StudentId).HasDatabaseName("ix_homework_submissions_student");

        builder.HasOne<HomeworkAssignment>()
            .WithMany()
            .HasForeignKey(submission => submission.HomeworkAssignmentId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Domain.Students.Student>()
            .WithMany()
            .HasForeignKey(submission => submission.StudentId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
