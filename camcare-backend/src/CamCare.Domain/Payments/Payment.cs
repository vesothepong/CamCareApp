using CamCare.Domain.Common;

namespace CamCare.Domain.Payments;

/// <summary>
/// One attempt to pay for a booking. A KHQR attempt holds the code the customer scans and its MD5,
/// which is how Bakong identifies the transfer. A booking can have several attempts; at most one succeeds.
/// </summary>
public sealed class Payment : Entity
{
    public const string BakongGateway = "bakong";

    private Payment()
    {
    }

    public Guid BookingId { get; private set; }

    /// <summary>The extra work this pays for; null for the job itself.</summary>
    public Guid? ExtraWorkId { get; private set; }
    public string Gateway { get; private set; } = null!;
    public string? GatewayRef { get; private set; }
    public string IdempotencyKey { get; private set; } = null!;
    public PaymentMethod Method { get; private set; }
    public decimal Amount { get; private set; }
    public string Currency { get; private set; } = "USD";
    public PaymentStatus Status { get; private set; }
    public DateTimeOffset? PaidAt { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public string? QrPayload { get; private set; }
    public string? QrMd5 { get; private set; }
    public DateTimeOffset? ExpiresAt { get; private set; }

    public static Payment StartKhqr(Guid bookingId, Money amount, string qrPayload, string qrMd5, DateTimeOffset expiresAt, DateTimeOffset now, Guid? extraWorkId = null)
    {
        if (amount.Amount <= 0)
        {
            throw new DomainException("payment.amount", "A payment needs an amount above zero.");
        }

        if (expiresAt <= now)
        {
            throw new DomainException("payment.expiry", "A payment code must expire in the future.");
        }

        return new Payment
        {
            BookingId = bookingId,
            ExtraWorkId = extraWorkId,
            Gateway = BakongGateway,
            IdempotencyKey = "khqr:" + qrMd5,
            Method = PaymentMethod.Khqr,
            Amount = amount.Amount,
            Currency = amount.Currency,
            Status = PaymentStatus.Pending,
            CreatedAt = now,
            QrPayload = qrPayload,
            QrMd5 = qrMd5,
            ExpiresAt = expiresAt,
        };
    }

    /// <summary>True while the customer can still pay with this code.</summary>
    public bool IsOpen(DateTimeOffset now) => Status == PaymentStatus.Pending && ExpiresAt is { } end && now < end;

    /// <summary>Records the transfer the gateway reported. The amount and currency must match exactly.</summary>
    public void Succeed(string gatewayRef, decimal paidAmount, string paidCurrency, DateTimeOffset paidAt)
    {
        if (Status == PaymentStatus.Succeeded)
        {
            return;
        }

        if (Status != PaymentStatus.Pending)
        {
            throw new DomainException("payment.closed", "This payment is closed.");
        }

        if (paidAmount != Amount || !string.Equals(paidCurrency, Currency, StringComparison.Ordinal))
        {
            throw new DomainException("payment.mismatch", $"The transfer of {paidAmount} {paidCurrency} does not match the {Amount} {Currency} due.");
        }

        if (string.IsNullOrWhiteSpace(gatewayRef))
        {
            throw new DomainException("payment.reference", "A succeeded payment needs the gateway's transaction reference.");
        }

        GatewayRef = gatewayRef.Length > 100 ? gatewayRef[..100] : gatewayRef;
        PaidAt = paidAt;
        Status = PaymentStatus.Succeeded;
    }

    /// <summary>True if a transfer of this amount and currency pays this payment exactly.</summary>
    public bool Matches(decimal paidAmount, string? paidCurrency) =>
        paidAmount == Amount && string.Equals(paidCurrency, Currency, StringComparison.Ordinal);

    /// <summary>The code expired, or the booking ended, before any transfer arrived.</summary>
    /// <summary>Records that <paramref name="refundedSoFar"/> of this payment has been sent back to the customer.</summary>
    public void RecordRefund(decimal refundedSoFar)
    {
        if (Status is not (PaymentStatus.Succeeded or PaymentStatus.PartiallyRefunded))
        {
            throw new DomainException("payment.not_refundable", "Only a succeeded payment can be refunded.");
        }

        if (refundedSoFar <= 0 || refundedSoFar > Amount)
        {
            throw new DomainException("refund.amount", "A refund must be more than zero and at most what was paid.");
        }

        Status = refundedSoFar == Amount ? PaymentStatus.Refunded : PaymentStatus.PartiallyRefunded;
    }

    public void Fail()
    {
        if (Status == PaymentStatus.Pending)
        {
            Status = PaymentStatus.Failed;
        }
    }
}
