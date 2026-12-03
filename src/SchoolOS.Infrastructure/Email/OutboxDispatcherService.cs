using MediatR;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SchoolOS.Application.Communication;

namespace SchoolOS.Infrastructure.Email;

/// <summary>
/// Background pump for the transactional outbox. Runs on a fixed interval; each tick dispatches
/// one batch through the MediatR command so the same code path is exercised by the admin
/// "dispatch now" endpoint and by tests. Failures are logged and retried on the next tick.
/// Can be disabled (Outbox:DispatcherEnabled=false) so tests and extra app instances do not
/// race for the same rows.
/// </summary>
public sealed class OutboxDispatcherService(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<OutboxDispatcherService> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("Outbox:DispatcherEnabled", true))
        {
            logger.LogInformation("Outbox background dispatcher is disabled by configuration.");
            return;
        }

        // Small initial delay so application startup (migrations/seed) finishes first.
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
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
                var report = await mediator.Send(new DispatchOutboxCommand(), stoppingToken);

                if (report.Processed > 0)
                {
                    logger.LogInformation(
                        "Outbox tick: {Processed} processed, {Sent} sent, {Failed} retrying, {DeadLettered} dead-lettered",
                        report.Processed,
                        report.Sent,
                        report.Failed,
                        report.DeadLettered);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Outbox dispatch tick failed; will retry in {Interval}", Interval);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
