using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SchoolOS.Application.Common;

namespace SchoolOS.Application.Students;

/// <summary>
/// Deletes files whose document row was soft-deleted longer ago than the retention window.
/// Documents are soft-deleted immediately (the row keeps its history) but the bytes stay on
/// disk until this sweep runs, so an accidental delete can still be un-deleted from a backup
/// and a download never races a delete.
/// </summary>
public sealed record SweepDeletedStudentDocumentsCommand : IRequest<DeletedFileSweepReport>;

public sealed record DeletedFileSweepReport(int Scanned, int Swept, int Failed, string? FirstError = null);

public sealed class SweepDeletedStudentDocumentsHandler(
    IAppDbContext db,
    IFileStorage storage,
    ILogger<SweepDeletedStudentDocumentsHandler> logger)
    : IRequestHandler<SweepDeletedStudentDocumentsCommand, DeletedFileSweepReport>
{
    /// <summary>
    /// Grace period between soft delete and byte removal. Comfortably longer than any
    /// support workflow that would restore a mistyped delete from the nightly backup.
    /// </summary>
    public static readonly TimeSpan Retention = TimeSpan.FromDays(30);

    /// <summary>Bound per tick so a large backlog never stalls the worker for long.</summary>
    private const int BatchSize = 200;

    public async Task<DeletedFileSweepReport> Handle(
        SweepDeletedStudentDocumentsCommand request,
        CancellationToken cancellationToken)
    {
        var cutoff = DateTimeOffset.UtcNow - Retention;

        var candidates = await db.StudentDocuments
            .Where(document => document.DeletedAt != null && document.DeletedAt < cutoff)
            .OrderBy(document => document.DeletedAt)
            .Take(BatchSize)
            .ToListAsync(cancellationToken);

        var swept = 0;
        var failed = 0;
        string? firstError = null;

        foreach (var document in candidates)
        {
            try
            {
                await storage.DeleteAsync(document.StoragePath, cancellationToken);

                // The row is removed through the context that loaded it, so a failed save
                // leaves it in place for the next tick instead of losing the pointer to the
                // bytes. A missing file is not an error: DeleteAsync is a no-op then, and
                // the row still has to go.
                db.StudentDocuments.Remove(document);
                swept++;
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                // A file can still be open when a download is streaming (Windows locks it),
                // and the row is the only record of where the bytes live, so it stays until
                // the bytes actually go. The next tick retries.
                logger.LogWarning(
                    exception,
                    "Sweeping deleted document {DocumentId} at {StoragePath} failed; will retry",
                    document.Id,
                    document.StoragePath);
                failed++;
                firstError ??= exception.GetBaseException().Message;
            }
        }

        if (swept > 0)
        {
            await db.SaveChangesAsync(cancellationToken);
        }

        return new DeletedFileSweepReport(candidates.Count, swept, failed, firstError);
    }
}
