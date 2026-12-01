using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SchoolOS.Domain.Academics;

namespace SchoolOS.Infrastructure.Persistence.Configurations;

public sealed class GradingPolicyConfiguration : IEntityTypeConfiguration<GradingPolicy>
{
    public void Configure(EntityTypeBuilder<GradingPolicy> builder)
    {
        builder.ToTable("grading_policies", AppModuleSchemas.Academics, table =>
        {
            table.HasCheckConstraint("ck_grading_policies_pass_mark", "pass_mark >= 0 AND pass_mark <= 100");
            table.HasCheckConstraint(
                "ck_grading_policies_rounding",
                "rounding_mode IN ('HalfUp', 'HalfEven', 'Floor')");
            table.HasCheckConstraint("ck_grading_policies_decimals", "display_decimals >= 0 AND display_decimals <= 2");
        });

        builder.HasKey(policy => policy.Id);
        builder.Property(policy => policy.NameEn).HasMaxLength(100).IsRequired();
        builder.Property(policy => policy.NameAr).HasMaxLength(100).IsRequired();
        builder.Property(policy => policy.PassMark).HasPrecision(5, 2);
        builder.Property(policy => policy.RoundingMode).HasConversion<string>().HasMaxLength(10).IsRequired();
        builder.Property(policy => policy.DisplayDecimals).HasDefaultValue(2);

        builder.HasIndex(policy => policy.GradeLevelId)
            .IsUnique()
            .HasDatabaseName("ux_grading_policies_level")
            .AreNullsDistinct(false);

        builder.HasOne<Domain.Structure.GradeLevel>()
            .WithMany()
            .HasForeignKey(policy => policy.GradeLevelId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class AssessmentConfiguration : IEntityTypeConfiguration<Assessment>
{
    public void Configure(EntityTypeBuilder<Assessment> builder)
    {
        builder.ToTable("assessments", AppModuleSchemas.Academics, table =>
        {
            table.HasCheckConstraint(
                "ck_assessments_status",
                "status IN ('Draft', 'Open', 'Closed', 'Approved', 'Published')");
            table.HasCheckConstraint("ck_assessments_max_marks", "max_marks > 0");
            table.HasCheckConstraint("ck_assessments_weight", "weight_percent >= 0 AND weight_percent <= 100");
        });

        builder.HasKey(assessment => assessment.Id);
        builder.Property(assessment => assessment.Type).HasMaxLength(50).IsRequired();
        builder.Property(assessment => assessment.Title).HasMaxLength(200).IsRequired();
        builder.Property(assessment => assessment.MaxMarks).HasPrecision(8, 2);
        builder.Property(assessment => assessment.WeightPercent).HasPrecision(5, 2);
        builder.Property(assessment => assessment.Status).HasConversion<string>().HasMaxLength(20).IsRequired();

        builder.HasIndex(assessment => new { assessment.ClassSectionId, assessment.SubjectId, assessment.AcademicTermId })
            .HasDatabaseName("ix_assessments_section_subject_term");
        builder.HasIndex(assessment => assessment.Status).HasDatabaseName("ix_assessments_status");

        builder.HasOne<Domain.Structure.AcademicTerm>()
            .WithMany()
            .HasForeignKey(assessment => assessment.AcademicTermId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Domain.Structure.ClassSection>()
            .WithMany()
            .HasForeignKey(assessment => assessment.ClassSectionId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Domain.Structure.Subject>()
            .WithMany()
            .HasForeignKey(assessment => assessment.SubjectId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Domain.Staff.StaffMember>()
            .WithMany()
            .HasForeignKey(assessment => assessment.StaffMemberId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class AssessmentComponentConfiguration : IEntityTypeConfiguration<AssessmentComponent>
{
    public void Configure(EntityTypeBuilder<AssessmentComponent> builder)
    {
        builder.ToTable("assessment_components", AppModuleSchemas.Academics, table =>
        {
            table.HasCheckConstraint("ck_assessment_components_max_marks", "max_marks > 0");
            table.HasCheckConstraint("ck_assessment_components_weight", "weight_percent >= 0 AND weight_percent <= 100");
            table.HasCheckConstraint("ck_assessment_components_sequence", "sequence > 0");
        });

        builder.HasKey(component => component.Id);
        builder.Property(component => component.Title).HasMaxLength(150).IsRequired();
        builder.Property(component => component.MaxMarks).HasPrecision(8, 2);
        builder.Property(component => component.WeightPercent).HasPrecision(5, 2);

        builder.HasIndex(component => new { component.AssessmentId, component.Sequence })
            .IsUnique()
            .HasDatabaseName("ux_components");

        builder.HasOne<Assessment>()
            .WithMany()
            .HasForeignKey(component => component.AssessmentId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class GradeConfiguration : IEntityTypeConfiguration<Grade>
{
    public void Configure(EntityTypeBuilder<Grade> builder)
    {
        builder.ToTable("grades", AppModuleSchemas.Academics, table =>
        {
            table.HasCheckConstraint(
                "ck_grades_status",
                "status IN ('Draft', 'Submitted', 'Approved', 'Published')");
            table.HasCheckConstraint("ck_grades_score", "score >= 0");
        });

        builder.HasKey(grade => grade.Id);
        builder.Property(grade => grade.Score).HasPrecision(8, 2);
        builder.Property(grade => grade.Status).HasConversion<string>().HasMaxLength(20).IsRequired();

        builder.HasIndex(grade => new { grade.StudentId, grade.ComponentId })
            .IsUnique()
            .HasDatabaseName("ux_grades");
        builder.HasIndex(grade => grade.ComponentId).HasDatabaseName("ix_grades_component");
        builder.HasIndex(grade => grade.Status).HasDatabaseName("ix_grades_status");
        builder.HasIndex(grade => grade.AssessmentId).HasDatabaseName("ix_grades_assessment");

        builder.HasOne<Domain.Students.Student>()
            .WithMany()
            .HasForeignKey(grade => grade.StudentId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Assessment>()
            .WithMany()
            .HasForeignKey(grade => grade.AssessmentId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<AssessmentComponent>()
            .WithMany()
            .HasForeignKey(grade => grade.ComponentId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Domain.Staff.StaffMember>()
            .WithMany()
            .HasForeignKey(grade => grade.EnteredByStaffId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class GradeChangeConfiguration : IEntityTypeConfiguration<GradeChange>
{
    public void Configure(EntityTypeBuilder<GradeChange> builder)
    {
        builder.ToTable("grade_changes", AppModuleSchemas.Academics);
        builder.HasKey(change => change.Id);
        builder.Property(change => change.OldScore).HasPrecision(8, 2);
        builder.Property(change => change.NewScore).HasPrecision(8, 2);
        builder.Property(change => change.Reason).HasMaxLength(500).IsRequired();
        builder.Property(change => change.ChangedAt).HasDefaultValueSql("now()");
        builder.HasIndex(change => change.GradeId).HasDatabaseName("ix_grade_changes_grade");

        builder.HasOne<Grade>()
            .WithMany()
            .HasForeignKey(change => change.GradeId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class TermSubjectResultConfiguration : IEntityTypeConfiguration<TermSubjectResult>
{
    public void Configure(EntityTypeBuilder<TermSubjectResult> builder)
    {
        builder.ToTable("term_subject_results", AppModuleSchemas.Academics, table =>
        {
            table.HasCheckConstraint(
                "ck_term_subject_results_outcome",
                "outcome IN ('Pass', 'Fail')");
            table.HasCheckConstraint("ck_term_subject_results_version", "version > 0");
        });

        builder.HasKey(result => result.Id);
        builder.Property(result => result.Average).HasPrecision(6, 2);
        builder.Property(result => result.Outcome).HasConversion<string>().HasMaxLength(10).IsRequired();
        builder.Property(result => result.ComputedAt).HasDefaultValueSql("now()");

        builder.HasIndex(result => new { result.StudentId, result.AcademicTermId, result.SubjectId, result.Version })
            .IsUnique()
            .HasDatabaseName("ux_term_results");

        builder.HasOne<Domain.Students.Student>()
            .WithMany()
            .HasForeignKey(result => result.StudentId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Domain.Structure.AcademicTerm>()
            .WithMany()
            .HasForeignKey(result => result.AcademicTermId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Domain.Structure.Subject>()
            .WithMany()
            .HasForeignKey(result => result.SubjectId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class ReportCardConfiguration : IEntityTypeConfiguration<ReportCard>
{
    public void Configure(EntityTypeBuilder<ReportCard> builder)
    {
        builder.ToTable("report_cards", AppModuleSchemas.Academics, table =>
            table.HasCheckConstraint("ck_report_cards_version", "version > 0"));

        builder.HasKey(card => card.Id);
        builder.Property(card => card.OverallAverage).HasPrecision(6, 2);
        builder.Property(card => card.PublishedAt).HasDefaultValueSql("now()");

        builder.HasIndex(card => new { card.StudentId, card.AcademicTermId, card.Version })
            .IsUnique()
            .HasDatabaseName("ux_report_cards");

        builder.HasOne<Domain.Students.Student>()
            .WithMany()
            .HasForeignKey(card => card.StudentId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Domain.Structure.AcademicTerm>()
            .WithMany()
            .HasForeignKey(card => card.AcademicTermId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
