using MediatR;
using Microsoft.EntityFrameworkCore;
using SchoolOS.Application.Common;
using SchoolOS.Domain.Academics;

namespace SchoolOS.Application.Academics;

public sealed record TermSubjectResultDto(
    Guid Id,
    Guid StudentId,
    Guid AcademicTermId,
    Guid SubjectId,
    string SubjectNameEn,
    string SubjectNameAr,
    decimal Average,
    string Outcome,
    int Version,
    DateTimeOffset ComputedAt);

public sealed record ReportCardDto(
    Guid Id,
    Guid StudentId,
    Guid AcademicTermId,
    decimal OverallAverage,
    int Version,
    DateTimeOffset PublishedAt,
    Guid PublishedByUserId,
    List<TermSubjectResultDto> Subjects);

public sealed record GetStudentReportCardQuery(Guid StudentId, Guid AcademicTermId) : IRequest<ReportCardDto>;

public sealed class GetStudentReportCardHandler(IAppDbContext db)
    : IRequestHandler<GetStudentReportCardQuery, ReportCardDto>
{
    public async Task<ReportCardDto> Handle(GetStudentReportCardQuery request, CancellationToken cancellationToken)
    {
        var card = await db.ReportCards.AsNoTracking()
            .Where(r => r.StudentId == request.StudentId && r.AcademicTermId == request.AcademicTermId)
            .OrderByDescending(r => r.Version)
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException("ReportCard", $"{request.StudentId}/{request.AcademicTermId}");

        var subjects = await (
            from result in db.TermSubjectResults.AsNoTracking()
            where result.StudentId == request.StudentId && result.AcademicTermId == request.AcademicTermId
            join subject in db.Subjects.AsNoTracking() on result.SubjectId equals subject.Id
            select new { result, subject }
        ).ToListAsync(cancellationToken);

        var latest = subjects
            .GroupBy(x => x.result.SubjectId)
            .Select(g => g.OrderByDescending(x => x.result.Version).First())
            .OrderBy(x => x.subject.NameEn)
            .Select(x => new TermSubjectResultDto(
                x.result.Id,
                x.result.StudentId,
                x.result.AcademicTermId,
                x.result.SubjectId,
                x.subject.NameEn,
                x.subject.NameAr,
                x.result.Average,
                x.result.Outcome.ToString(),
                x.result.Version,
                x.result.ComputedAt))
            .ToList();

        return new ReportCardDto(
            card.Id,
            card.StudentId,
            card.AcademicTermId,
            card.OverallAverage,
            card.Version,
            card.PublishedAt,
            card.PublishedByUserId,
            latest);
    }
}

public sealed record ListTermSubjectResultsQuery(Guid AcademicTermId, Guid ClassSectionId) : IRequest<List<TermSubjectResultDto>>;

public sealed class ListTermSubjectResultsHandler(IAppDbContext db)
    : IRequestHandler<ListTermSubjectResultsQuery, List<TermSubjectResultDto>>
{
    public async Task<List<TermSubjectResultDto>> Handle(
        ListTermSubjectResultsQuery request,
        CancellationToken cancellationToken)
    {
        var studentIds = await db.Enrollments.AsNoTracking()
            .Where(e => e.ClassSectionId == request.ClassSectionId && e.Status == Domain.Students.EnrollmentStatus.Enrolled)
            .Select(e => e.StudentId)
            .Distinct()
            .ToListAsync(cancellationToken);

        var rows = await (
            from result in db.TermSubjectResults.AsNoTracking()
            where result.AcademicTermId == request.AcademicTermId && studentIds.Contains(result.StudentId)
            join subject in db.Subjects.AsNoTracking() on result.SubjectId equals subject.Id
            select new { result, subject }
        ).ToListAsync(cancellationToken);

        return rows
            .GroupBy(x => new { x.result.StudentId, x.result.SubjectId })
            .Select(g => g.OrderByDescending(x => x.result.Version).First())
            .OrderBy(x => x.result.StudentId).ThenBy(x => x.subject.NameEn)
            .Select(x => new TermSubjectResultDto(
                x.result.Id,
                x.result.StudentId,
                x.result.AcademicTermId,
                x.result.SubjectId,
                x.subject.NameEn,
                x.subject.NameAr,
                x.result.Average,
                x.result.Outcome.ToString(),
                x.result.Version,
                x.result.ComputedAt))
            .ToList();
    }
}
