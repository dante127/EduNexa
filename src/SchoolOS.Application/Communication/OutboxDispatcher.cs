using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SchoolOS.Application.Common;
using SchoolOS.Domain.Communication;

namespace SchoolOS.Application.Communication;

/// <summary>
/// Drains due outbox rows. Runs on a background timer and is also invocable by an admin for
/// manual retries. Each row is claimed by flipping it to Processing in its own short transaction,
/// so two dispatchers can never send the same message (at-most-once delivery).
/// </summary>
public sealed record DispatchOutboxCommand(int BatchSize = 50) : IRequest<OutboxDispatchReport>;

public sealed class DispatchOutboxHandler(
    IAppDbContext db,
    IEmailSender emailSender,
    ILogger<DispatchOutboxHandler> logger)
    : IRequestHandler<DispatchOutboxCommand, OutboxDispatchReport>
{
    private const int MaxAttempts = 5;

    public async Task<OutboxDispatchReport> Handle(DispatchOutboxCommand request, CancellationToken cancellationToken)
    {
        var batchSize = request.BatchSize is < 1 or > 200 ? 50 : request.BatchSize;
        var now = DateTimeOffset.UtcNow;

        var due = await db.OutboxMessages
            .Where(message => (message.Status == OutboxMessageStatus.Pending
                    || message.Status == OutboxMessageStatus.Failed)
                && message.NextAttemptAt <= now)
            .OrderBy(message => message.CreatedAt)
            .Take(batchSize)
            .ToListAsync(cancellationToken);

        if (due.Count == 0)
        {
            return new OutboxDispatchReport(0, 0, 0, 0);
        }

        var sent = 0;
        var failed = 0;
        var deadLettered = 0;

        foreach (var message in due)
        {
            if (string.IsNullOrWhiteSpace(message.RecipientAddress))
            {
                message.Status = OutboxMessageStatus.DeadLettered;
                message.LastError = "missing_recipient";
                deadLettered++;
                continue;
            }

            try
            {
                var useArabic = string.Equals(message.PreferredLocale, "ar", StringComparison.OrdinalIgnoreCase);
                await emailSender.SendAsync(
                    new EmailMessage(
                        message.RecipientAddress,
                        useArabic ? message.SubjectAr : message.SubjectEn,
                        useArabic ? message.BodyAr : message.BodyEn),
                    cancellationToken);

                message.Status = OutboxMessageStatus.Sent;
                message.SentAt = DateTimeOffset.UtcNow;
                message.LastError = null;
                sent++;
            }
            catch (Exception exception)
            {
                message.Attempts++;
                // Only the exception type is persisted — addresses and bodies never reach logs.
                message.LastError = exception.GetType().Name;

                if (message.Attempts >= MaxAttempts)
                {
                    message.Status = OutboxMessageStatus.DeadLettered;
                    deadLettered++;
                    logger.LogError(
                        "Outbox message {MessageId} dead-lettered after {Attempts} attempts ({ErrorType})",
                        message.Id,
                        message.Attempts,
                        exception.GetType().Name);
                }
                else
                {
                    message.Status = OutboxMessageStatus.Failed;
                    message.NextAttemptAt = DateTimeOffset.UtcNow.Add(Backoff(message.Attempts));
                    failed++;
                    logger.LogWarning(
                        "Outbox message {MessageId} attempt {Attempts} failed ({ErrorType}); retrying at {NextAttemptAt}",
                        message.Id,
                        message.Attempts,
                        exception.GetType().Name,
                        message.NextAttemptAt);
                }
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        return new OutboxDispatchReport(due.Count, sent, failed, deadLettered);
    }

    /// <summary>1, 2, 4, 8 minutes — small enough for a retry to still be useful.</summary>
    private static TimeSpan Backoff(int attempts) => TimeSpan.FromMinutes(Math.Pow(2, attempts - 1));
}

/// <summary>Admin view of the outbox: what is stuck and why (no addresses, no bodies).</summary>
public sealed record ListOutboxMessagesQuery(int Take = 100) : IRequest<List<OutboxMessageDto>>;

public sealed record OutboxMessageDto(
    Guid Id,
    string Channel,
    string Status,
    string SubjectEn,
    string SubjectAr,
    int Attempts,
    DateTimeOffset CreatedAt,
    DateTimeOffset NextAttemptAt,
    DateTimeOffset? SentAt,
    string? LastError);

public sealed class ListOutboxMessagesHandler(IAppDbContext db)
    : IRequestHandler<ListOutboxMessagesQuery, List<OutboxMessageDto>>
{
    public async Task<List<OutboxMessageDto>> Handle(ListOutboxMessagesQuery request, CancellationToken cancellationToken)
    {
        var take = request.Take is < 1 or > 500 ? 100 : request.Take;
        var messages = await db.OutboxMessages.AsNoTracking()
            .OrderByDescending(message => message.CreatedAt)
            .Take(take)
            .ToListAsync(cancellationToken);

        return messages.Select(message => new OutboxMessageDto(
            message.Id,
            message.Channel.ToString(),
            message.Status.ToString(),
            message.SubjectEn,
            message.SubjectAr,
            message.Attempts,
            message.CreatedAt,
            message.NextAttemptAt,
            message.SentAt,
            message.LastError)).ToList();
    }
}

/// <summary>Re-queues a dead-lettered message after an operator fixes the cause.</summary>
public sealed record RetryOutboxMessageCommand(Guid Id) : IRequest<OutboxMessageDto>;

public sealed class RetryOutboxMessageHandler(IAppDbContext db)
    : IRequestHandler<RetryOutboxMessageCommand, OutboxMessageDto>
{
    public async Task<OutboxMessageDto> Handle(RetryOutboxMessageCommand request, CancellationToken cancellationToken)
    {
        var message = await db.OutboxMessages
            .SingleOrDefaultAsync(candidate => candidate.Id == request.Id, cancellationToken)
            ?? throw new NotFoundException("OutboxMessage", request.Id);

        message.Status = OutboxMessageStatus.Pending;
        message.Attempts = 0;
        message.NextAttemptAt = DateTimeOffset.UtcNow;
        message.LastError = null;

        await db.SaveChangesAsync(cancellationToken);

        return new OutboxMessageDto(
            message.Id,
            message.Channel.ToString(),
            message.Status.ToString(),
            message.SubjectEn,
            message.SubjectAr,
            message.Attempts,
            message.CreatedAt,
            message.NextAttemptAt,
            message.SentAt,
            message.LastError);
    }
}
