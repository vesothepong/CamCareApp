using Microsoft.Extensions.Logging;
using CamCare.Application.Abstractions;
using CamCare.Domain.Auth;

namespace CamCare.Infrastructure.Auth;

/// <summary>
/// Development only: writes the code to the log instead of sending an SMS. It is registered only in the Development
/// environment, so production cannot start without a real SMS sender.
/// </summary>
internal sealed class LogOtpSender(ILogger<LogOtpSender> logger) : IOtpSender
{
    public Task SendAsync(PhoneNumber phone, string code, CancellationToken cancellationToken)
    {
        OtpLog.DevelopmentCode(logger, phone.E164, code);
        return Task.CompletedTask;
    }
}

internal static partial class OtpLog
{
    [LoggerMessage(Level = LogLevel.Warning, Message = "DEVELOPMENT ONLY: one-time code for {Phone} is {Code}")]
    public static partial void DevelopmentCode(ILogger logger, string phone, string code);
}
