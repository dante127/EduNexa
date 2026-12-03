using Microsoft.EntityFrameworkCore;
using SchoolOS.Application.Common;
using SchoolOS.Domain.Academics;

namespace SchoolOS.Application.Academics;

internal static class AcademicsPublishing
{
    /// <summary>
    /// Recomputes term results and materializes report cards. Returns the report cards created
    /// in this pass so the caller can notify families only on the first publication, not on
    /// every recomputation.
    /// </summary>
    public static async Task<List<ReportCard>> MaterializeTermResultsAsync(
        IAppDbContext db,
        Guid academicTermId,
        Guid classSectionId,
        Guid publishedByUserId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var term = await db.AcademicTerms.AsNoTracking()
            .SingleAsync(t => t.Id == academicTermId, cancellationToken);
        var section = await db.ClassSections.AsNoTracking()
            .SingleAsync(s => s.Id == classSectionId, cancellationToken);

        var studentIds = await db.Enrollments.AsNoTracking()
            .Where(e => e.ClassSectionId == classSectionId
                && e.AcademicYearId == term.AcademicYearId
                && e.Status == Domain.Students.EnrollmentStatus.Enrolled)
            .Select(e => e.StudentId)
            .Distinct()
            .ToListAsync(cancellationToken);

        if (studentIds.Count == 0)
            return [];

        var gradeLevelId = section.GradeLevelId;
        var policy = await db.GradingPolicies.AsNoTracking()
            .Where(p => p.GradeLevelId == gradeLevelId || p.GradeLevelId == null)
            .OrderByDescending(p => p.GradeLevelId.HasValue)
            .FirstOrDefaultAsync(cancellationToken);

        var passMark = policy?.PassMark ?? 50m;
        var roundingMode = policy?.RoundingMode ?? RoundingMode.HalfUp;
        var decimals = policy?.DisplayDecimals ?? 2;

        var publishedAssessments = await db.Assessments.AsNoTracking()
            .Where(a => a.AcademicTermId == academicTermId
                && a.ClassSectionId == classSectionId
                && a.Status == AssessmentStatus.Published)
            .ToListAsync(cancellationToken);

        var assessmentsBySubject = publishedAssessments.GroupBy(a => a.SubjectId).ToList();
        if (assessmentsBySubject.Count == 0)
            return [];

        var assessmentIds = publishedAssessments.Select(a => a.Id).ToList();
        var components = await db.AssessmentComponents.AsNoTracking()
            .Where(c => assessmentIds.Contains(c.AssessmentId))
            .ToListAsync(cancellationToken);
        var componentIds = components.Select(c => c.Id).ToList();

        var grades = await db.Grades.AsNoTracking()
            .Where(g => studentIds.Contains(g.StudentId)
                && componentIds.Contains(g.ComponentId)
                && g.Status == GradeStatus.Published)
            .ToListAsync(cancellationToken);

        var gradesByStudentComponent = grades.ToDictionary(g => (g.StudentId, g.ComponentId), g => g.Score);
        var componentsByAssessment = components.GroupBy(c => c.AssessmentId)
            .ToDictionary(g => g.Key, g => g.OrderBy(c => c.Sequence).ToList());

        var newResults = new List<TermSubjectResult>();

        foreach (var subjectGroup in assessmentsBySubject)
        {
            var subjectId = subjectGroup.Key;
            var subjectAssessments = subjectGroup.ToList();
            var subjectWeightSum = subjectAssessments.Sum(a => a.WeightPercent);
            // Only materialize when the published assessment weights for this subject total 100.
            if (Math.Abs(subjectWeightSum - 100m) > 0.01m)
                continue;

            foreach (var studentId in studentIds)
            {
                decimal subjectTotal = 0m;
                var hasAny = false;

                foreach (var assessment in subjectAssessments)
                {
                    if (!componentsByAssessment.TryGetValue(assessment.Id, out var assessmentComponents)
                        || assessmentComponents.Count == 0)
                        continue;

                    decimal assessmentScore = 0m;
                    bool assessmentHasAny = false;
                    foreach (var component in assessmentComponents)
                    {
                        if (gradesByStudentComponent.TryGetValue((studentId, component.Id), out var score))
                        {
                            var componentRatio = component.MaxMarks == 0 ? 0m : score / component.MaxMarks;
                            assessmentScore += componentRatio * component.WeightPercent;
                            assessmentHasAny = true;
                        }
                    }

                    if (assessmentHasAny)
                    {
                        // assessmentScore is on 0..100 scale (component weights sum to 100).
                        subjectTotal += assessmentScore * (assessment.WeightPercent / 100m);
                        hasAny = true;
                    }
                }

                if (!hasAny)
                    continue;

                var rounded = Round(subjectTotal, decimals, roundingMode);
                var outcome = rounded >= passMark ? ResultOutcome.Pass : ResultOutcome.Fail;

                var existingMaxVersion = await db.TermSubjectResults
                    .Where(r => r.StudentId == studentId
                        && r.AcademicTermId == academicTermId
                        && r.SubjectId == subjectId)
                    .MaxAsync(r => (int?)r.Version, cancellationToken) ?? 0;

                // Account for results added earlier in this same materialization pass.
                var localMax = newResults
                    .Where(r => r.StudentId == studentId && r.AcademicTermId == academicTermId && r.SubjectId == subjectId)
                    .Select(r => (int?)r.Version)
                    .Max() ?? 0;
                var nextVersion = Math.Max(existingMaxVersion, localMax) + 1;

                var result = new TermSubjectResult
                {
                    Id = Guid.NewGuid(),
                    StudentId = studentId,
                    AcademicTermId = academicTermId,
                    SubjectId = subjectId,
                    Average = rounded,
                    Outcome = outcome,
                    Version = nextVersion,
                    ComputedAt = now
                };
                db.TermSubjectResults.Add(result);
                newResults.Add(result);
            }
        }

        if (newResults.Count > 0)
            await db.SaveChangesAsync(cancellationToken);

        return await MaterializeReportCardsAsync(
            db, academicTermId, classSectionId, studentIds, publishedByUserId, now, cancellationToken, newResults);
    }

    private static async Task<List<ReportCard>> MaterializeReportCardsAsync(
        IAppDbContext db,
        Guid academicTermId,
        Guid classSectionId,
        List<Guid> studentIds,
        Guid publishedByUserId,
        DateTimeOffset now,
        CancellationToken cancellationToken,
        List<TermSubjectResult> pendingResults)
    {
        var subjectIds = await db.Assessments.AsNoTracking()
            .Where(a => a.AcademicTermId == academicTermId
                && a.ClassSectionId == classSectionId
                && a.Status == AssessmentStatus.Published)
            .Select(a => a.SubjectId)
            .Distinct()
            .ToListAsync(cancellationToken);

        if (subjectIds.Count == 0)
            return [];

        var publishedCards = new List<ReportCard>();

        foreach (var studentId in studentIds)
        {
            var dbLatestPerSubject = await db.TermSubjectResults.AsNoTracking()
                .Where(r => r.StudentId == studentId
                    && r.AcademicTermId == academicTermId
                    && subjectIds.Contains(r.SubjectId))
                .GroupBy(r => r.SubjectId)
                .Select(g => g.OrderByDescending(r => r.Version).First())
                .ToListAsync(cancellationToken);

            var merged = dbLatestPerSubject.ToDictionary(r => r.SubjectId, r => r);
            foreach (var pending in pendingResults.Where(r => r.StudentId == studentId))
            {
                if (!merged.TryGetValue(pending.SubjectId, out var existing) || pending.Version > existing.Version)
                    merged[pending.SubjectId] = pending;
            }

            var latestPerSubject = merged.Values.Where(r => subjectIds.Contains(r.SubjectId)).ToList();
            if (latestPerSubject.Count == 0)
                continue;

            // Report card is only materialized when all published subjects for the section have a result.
            if (latestPerSubject.Select(r => r.SubjectId).Distinct().Count() != subjectIds.Count)
                continue;

            var overall = latestPerSubject.Average(r => r.Average);
            var existingMaxVersion = await db.ReportCards
                .Where(r => r.StudentId == studentId && r.AcademicTermId == academicTermId)
                .MaxAsync(r => (int?)r.Version, cancellationToken) ?? 0;

            var card = new ReportCard
            {
                Id = Guid.NewGuid(),
                StudentId = studentId,
                AcademicTermId = academicTermId,
                OverallAverage = Math.Round(overall, 2, MidpointRounding.AwayFromZero),
                Version = existingMaxVersion + 1,
                PublishedAt = now,
                PublishedByUserId = publishedByUserId
            };
            db.ReportCards.Add(card);
            publishedCards.Add(card);
        }

        return publishedCards;
    }

    private static decimal Round(decimal value, int decimals, RoundingMode mode)
    {
        var midpoint = mode switch
        {
            RoundingMode.HalfEven => MidpointRounding.ToEven,
            RoundingMode.Floor => MidpointRounding.ToZero,
            _ => MidpointRounding.AwayFromZero
        };

        if (mode == RoundingMode.Floor)
        {
            var factor = (decimal)Math.Pow(10, decimals);
            return Math.Floor(value * factor) / factor;
        }

        return Math.Round(value, decimals, midpoint);
    }
}
