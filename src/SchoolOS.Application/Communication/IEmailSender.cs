namespace SchoolOS.Application.Communication;

/// <summary>
/// Replaceable email transport (Q5). The dispatcher depends on this contract only, so a real
/// SMTP relay can be swapped for a dev catcher or an API provider without touching the outbox.
/// </summary>
public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default);
}

public sealed record EmailMessage(
    string To,
    string Subject,
    string Body,
    bool IsHtml = false);

/// <summary>Outcome of one dispatch batch, surfaced by the admin endpoint and health metrics.</summary>
public sealed record OutboxDispatchReport(int Processed, int Sent, int Failed, int DeadLettered);
