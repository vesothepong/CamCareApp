using Microsoft.Extensions.Logging;

namespace CamCare.Infrastructure.Payments;

/// <summary>Writes why Bakong could not check a payment. The customer only sees that payments can't be confirmed now.</summary>
internal static partial class BakongLog
{
    [LoggerMessage(Level = LogLevel.Warning, Message = "KHQR payments paused: {Reason}")]
    public static partial void Paused(ILogger logger, string reason);
}
