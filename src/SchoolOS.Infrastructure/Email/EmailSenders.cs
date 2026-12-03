using System.Net;
using System.Net.Mail;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SchoolOS.Application.Communication;

namespace SchoolOS.Infrastructure.Email;

/// <summary>
/// SMTP transport. The outbox dispatcher depends only on <see cref="IEmailSender"/>, so this
/// class can be swapped for a relay API without touching the outbox schema or retry logic.
/// Mail bodies are never written to logs; failures surface as exceptions and the dispatcher
/// records only the exception type on the outbox row.
/// </summary>
public sealed class SmtpEmailSender(IOptions<EmailOptions> options, ILogger<SmtpEmailSender> logger) : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        var settings = options.Value;

        using var client = new SmtpClient(settings.Host, settings.Port)
        {
            EnableSsl = settings.UseSsl,
            DeliveryMethod = SmtpDeliveryMethod.Network
        };

        if (!string.IsNullOrEmpty(settings.Username))
        {
            client.Credentials = new NetworkCredential(settings.Username, settings.Password);
        }

        using var mail = new MailMessage
        {
            From = new MailAddress(settings.FromAddress, settings.FromName),
            Subject = message.Subject,
            Body = message.Body,
            IsBodyHtml = message.IsHtml
        };
        mail.To.Add(new MailAddress(message.To));

        try
        {
            await client.SendMailAsync(mail, cancellationToken);
        }
        catch (Exception exception)
        {
            logger.LogWarning(
                "SMTP delivery failed ({ErrorType}) for host {Host}:{Port}",
                exception.GetType().Name,
                settings.Host,
                settings.Port);
            throw;
        }
    }
}

/// <summary>
/// Development "catcher": writes each message as an .eml file under a local directory so the
/// acceptance check ("email delivered in dev catcher with correct locale") can inspect it.
/// </summary>
public sealed class FileCatcherEmailSender(IOptions<EmailOptions> options, IHostEnvironment environment)
    : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        var settings = options.Value;
        var root = Path.GetFullPath(Path.IsPathRooted(settings.CatcherDirectory)
            ? settings.CatcherDirectory
            : Path.Combine(environment.ContentRootPath, settings.CatcherDirectory));

        Directory.CreateDirectory(root);

        var safeRecipient = string.Concat(message.To.Select(character =>
            char.IsLetterOrDigit(character) || character is '.' or '@' or '-' or '_' ? character : '_'));
        var file = Path.Combine(
            root,
            $"{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss-fff}-{safeRecipient}-{Guid.NewGuid():N}.eml");

        var headers = string.Join(
            Environment.NewLine,
            $"From: {settings.FromAddress}",
            $"To: {message.To}",
            $"Subject: {message.Subject}",
            $"Date: {DateTimeOffset.UtcNow:R}",
            $"Content-Type: {(message.IsHtml ? "text/html" : "text/plain")}; charset=utf-8");

        await File.WriteAllTextAsync(
            file,
            headers + Environment.NewLine + Environment.NewLine + message.Body,
            cancellationToken);
    }
}
