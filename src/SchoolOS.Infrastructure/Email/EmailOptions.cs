namespace SchoolOS.Infrastructure.Email;

/// <summary>
/// Email transport configuration (Q5). <see cref="Mode"/> selects the transport:
/// <c>Smtp</c> for a real relay, <c>FileCatcher</c> for local development. No credentials are
/// ever logged; the password is read from configuration/user-secrets only.
/// </summary>
public sealed class EmailOptions
{
    public const string SectionName = "Email";

    public string Mode { get; set; } = "FileCatcher";

    public string Host { get; set; } = "localhost";

    public int Port { get; set; } = 1025;

    public bool UseSsl { get; set; }

    public string? Username { get; set; }

    public string? Password { get; set; }

    public string FromAddress { get; set; } = "no-reply@schoolos.local";

    public string FromName { get; set; } = "SchoolOS";

    /// <summary>Directory the file catcher writes messages to (development only).</summary>
    public string CatcherDirectory { get; set; } = "storage/emails";
}
