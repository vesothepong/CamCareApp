using CamCare.Domain.Common;

namespace CamCare.Domain.Payments;

/// <summary>What the gateway told us about a payment, kept as received. The gateway event id is unique, so nothing is recorded twice.</summary>
public sealed class PaymentEvent : Entity
{
    private PaymentEvent()
    {
    }

    public Guid? PaymentId { get; private set; }
    public string GatewayEventId { get; private set; } = null!;
    public string Payload { get; private set; } = null!;
    public DateTimeOffset ReceivedAt { get; private set; }

    public static PaymentEvent Record(Guid paymentId, string gatewayEventId, string payloadJson, DateTimeOffset now) => new()
    {
        PaymentId = paymentId,
        GatewayEventId = gatewayEventId.Length > 100 ? gatewayEventId[..100] : gatewayEventId,
        Payload = string.IsNullOrWhiteSpace(payloadJson) ? "{}" : payloadJson,
        ReceivedAt = now,
    };
}
