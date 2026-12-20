using System.Net;
using System.Net.Mail;
using Microsoft.Extensions.Logging;
using CamCare.Application.Features.Auth;

namespace CamCare.Infrastructure.Auth;

/// <summary>Where emails go out: an SMTP server such as Gmail (smtp.gmail.com, port 587, app password) or Brevo.</summary>
public sealed class EmailOptions
{
    public string? SmtpHost { get; set; }

    public int SmtpPort { get; set; } = 587;

    public string? Username { get; set; }

    public string? Password { get; set; }

    /// <summary>The sender address. Gmail only sends as the signed-in address (or an alias set up in Gmail).</summary>
    public string? From { get; set; }

    public string FromName { get; set; } = "CamCare";

    public bool IsConfigured => !string.IsNullOrWhiteSpace(SmtpHost) && !string.IsNullOrWhiteSpace(From);
}

/// <summary>Sends through SMTP with TLS (STARTTLS on port 587). One connection per email: CamCare sends few emails.</summary>
internal sealed class SmtpEmailSender(EmailOptions options, ILogger<SmtpEmailSender> logger) : IEmailSender
{
    public async Task SendAsync(string recipient, string subject, string body, CancellationToken cancellationToken)
    {
        using var message = new MailMessage
        {
            From = new MailAddress(options.From!, options.FromName),
            Subject = subject,
            Body = body,
            IsBodyHtml = false,
            BodyEncoding = System.Text.Encoding.UTF8,
            SubjectEncoding = System.Text.Encoding.UTF8,
        };
        message.To.Add(new MailAddress(recipient));

        using var client = new SmtpClient(options.SmtpHost!, options.SmtpPort)
        {
            EnableSsl = true,
            DeliveryMethod = SmtpDeliveryMethod.Network,
            Credentials = string.IsNullOrEmpty(options.Username) ? null : new NetworkCredential(options.Username, options.Password),
            Timeout = 20_000,
        };

        try
        {
            await client.SendMailAsync(message, cancellationToken);
        }
        catch (SmtpException ex)
        {
            // The person sees the same answer as always (a code was sent if the account exists); the log says why it failed.
            EmailLog.SendFailed(logger, options.SmtpHost!, ex.StatusCode.ToString(), ex);
        }
    }
}

/// <summary>Development without SMTP settings: writes the email to the log, so the code can be read there.</summary>
internal sealed class LogEmailSender(ILogger<LogEmailSender> logger) : IEmailSender
{
    public Task SendAsync(string recipient, string subject, string body, CancellationToken cancellationToken)
    {
        EmailLog.DevelopmentEmail(logger, recipient, subject);
        return Task.CompletedTask;
    }
}

internal static partial class EmailLog
{
    [LoggerMessage(Level = LogLevel.Warning, Message = "DEVELOPMENT ONLY: email to {To}: {Subject}")]
    public static partial void DevelopmentEmail(ILogger logger, string to, string subject);

    [LoggerMessage(Level = LogLevel.Error, Message = "Email could not be sent through {Host} ({Status})")]
    public static partial void SendFailed(ILogger logger, string host, string status, Exception exception);
}

/// <summary>Outside Development no phone codes are sent: customers and providers sign in with email and password.</summary>
internal sealed class DisabledOtpSender : CamCare.Application.Abstractions.IOtpSender
{
    public Task SendAsync(CamCare.Domain.Auth.PhoneNumber phone, string code, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("Phone codes are turned off. Customers and providers sign in with email and password.");
}
