using MediatR;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SchoolOS.Application.Students;

namespace SchoolOS.Infrastructure.Storage;

/// <summary>
/// Background sweep for soft-deleted student document files. Rows are soft-deleted at once
/// (so the history and the audit trail survive); the bytes are removed here after the
/// retention window. Can be disabled (Storage:SweepEnabled=false) so tests and extra app
/// instances do not race for the same rows.
/// </summary>
public sealed class DeletedDocumentSweepService(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<DeletedDocumentSweepService> logger) : BackgroundService
{
    // Hourly: the retention window is measured in days, so there is no reason to poll often.
    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("Storage:SweepEnabled", true))
        {
            logger.LogInformation("Deleted-document sweep is disabled by configuration.");
            return;
        }

        // Small initial delay so application startup (migrations/seed) finishes first.
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
                var report = await mediator.Send(new SweepDeletedStudentDocumentsCommand(), stoppingToken);

                if (report.Scanned > 0)
                {
                    logger.LogInformation(
                        "Deleted-document sweep: {Swept} files removed, {Failed} failed, {Scanned} candidates",
                        report.Swept,
                        report.Failed,
                        report.Scanned);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Deleted-document sweep failed; will retry in {Interval}", Interval);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
