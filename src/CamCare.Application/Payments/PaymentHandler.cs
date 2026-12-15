using CamCare.Application.Abstractions;
using CamCare.Application.Common;
using CamCare.Application.Features.Marketplace;
using CamCare.Domain;
using CamCare.Domain.Bookings;
using CamCare.Domain.Common;
using CamCare.Domain.Payments;

namespace CamCare.Application.Payments;

public sealed record PaymentView(
    Guid Id,
    Guid BookingId,
    string BookingCode,
    PaymentStatus Status,
    decimal Amount,
    string Currency,
    string? Qr,
    string? Md5,
    DateTimeOffset? ExpiresAt,
    DateTimeOffset? PaidAt,
    BookingStatus BookingStatus);

/// <summary>
/// Paying for a booking with KHQR (use case UC-13). The customer gets a code for the exact total; the app then asks
/// for the payment again (or the background checker does) until Bakong reports the transfer, which moves the booking to paid.
/// </summary>
public sealed class PaymentHandler(
    ICurrentUser user,
    IBookingRepository bookings,
    IPaymentRepository payments,
    IKhqrGateway gateway,
    KhqrMerchant merchant,
    IAuditLog audit,
    IUnitOfWork unitOfWork,
    IClock clock)
{
    /// <summary>How long one code stays valid. A new code can be made while the booking still waits for payment.</summary>
    public static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(10);

    /// <summary>Codes stop this long before the booking's payment hold ends, so a late transfer cannot reach an expired booking.</summary>
    public static readonly TimeSpan SafetyMargin = TimeSpan.FromMinutes(2);

    public async Task<Result<PaymentView>> StartKhqrAsync(Guid bookingId, CancellationToken cancellationToken)
    {
        if (Guard.SignedIn(user, out var userId) is { } denied)
        {
            return Guard.Fail<PaymentView>(denied);
        }

        var booking = await bookings.FindAsync(bookingId, cancellationToken);
        if (booking is null || !booking.IsParticipant(userId))
        {
            return Guard.NotFound<PaymentView>("booking");
        }

        if (booking.CustomerId != userId)
        {
            return Result.Fail<PaymentView>(ErrorKind.Forbidden, "payment.customer_only", "Only the customer pays for a booking.");
        }

        if (booking.Status != BookingStatus.PaymentPending || booking.Total is not { } total)
        {
            return Result.Fail<PaymentView>(ErrorKind.Conflict, "payment.not_due", "This booking is not waiting for payment.");
        }

        var now = clock.UtcNow;
        var open = await payments.FindPendingForBookingAsync(bookingId, cancellationToken);
        if (open is not null && open.IsOpen(now))
        {
            // Asking twice returns the same code, so a double tap never creates two codes.
            return Result.Ok(View(open, booking));
        }

        var holdEnds = booking.StatusChangedAt + Booking.PaymentHold - SafetyMargin;
        var expiresAt = now + CodeLifetime < holdEnds ? now + CodeLifetime : holdEnds;
        if (expiresAt - now < TimeSpan.FromMinutes(1))
        {
            return Result.Fail<PaymentView>(ErrorKind.Conflict, "payment.hold_ending", "The time to pay for this booking has nearly run out. Ask the provider to book again.");
        }

        open?.Fail();

        var code = Khqr.Build(new KhqrRequest(
            merchant.BakongAccountId,
            merchant.MerchantName,
            merchant.MerchantCity,
            total,
            booking.Currency,
            booking.Code,
            "CamCare",
            "App",
            now,
            expiresAt));

        var payment = Payment.StartKhqr(booking.Id, new Money(total, booking.Currency), code.Payload, code.Md5, expiresAt, now);
        await payments.AddAsync(payment, cancellationToken);
        await audit.RecordAsync(userId, "payment.khqr_started", "payment", payment.Id, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Ok(View(payment, booking));
    }

    /// <summary>The payment as it is now. A pending payment is checked with Bakong first, so the app can simply ask again.</summary>
    public async Task<Result<PaymentView>> GetAsync(Guid paymentId, CancellationToken cancellationToken)
    {
        if (Guard.SignedIn(user, out var userId) is { } denied)
        {
            return Guard.Fail<PaymentView>(denied);
        }

        var payment = await payments.FindAsync(paymentId, cancellationToken);
        var booking = payment is null ? null : await bookings.FindAsync(payment.BookingId, cancellationToken);
        if (payment is null || booking is null || !booking.IsParticipant(userId))
        {
            return Guard.NotFound<PaymentView>("payment");
        }

        if (payment.Status == PaymentStatus.Pending)
        {
            await ConfirmAsync(payment, booking, cancellationToken);
        }

        return Result.Ok(View(payment, booking));
    }

    /// <summary>
    /// Asks Bakong about one pending payment and applies the answer: paid moves the booking to paid; an expired code is closed.
    /// Returns true if anything changed. Used by <see cref="GetAsync"/> and by the background checker.
    /// </summary>
    public async Task<bool> ConfirmAsync(Payment payment, Booking booking, CancellationToken cancellationToken)
    {
        if (payment.Status != PaymentStatus.Pending || payment.QrMd5 is null)
        {
            return false;
        }

        var now = clock.UtcNow;
        var check = await gateway.CheckAsync(payment.QrMd5, cancellationToken);
        if (check.Paid)
        {
            payment.Succeed(check.TransactionRef ?? string.Empty, check.Amount ?? 0m, check.Currency ?? string.Empty, now);

            // The database allows a booking to become paid only once a succeeded payment exists,
            // so the payment is written first, then the booking, in one transaction.
            await unitOfWork.CheckpointAsync(cancellationToken);
            if (booking.Status == BookingStatus.PaymentPending)
            {
                booking.MarkPaid(hasSucceededPayment: true, now);
            }

            await audit.RecordAsync(null, "payment.succeeded", "payment", payment.Id, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return true;
        }

        if (!payment.IsOpen(now))
        {
            payment.Fail();
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return true;
        }

        return false;
    }

    private static PaymentView View(Payment p, Booking b) =>
        new(p.Id, b.Id, b.Code, p.Status, p.Amount, p.Currency,
            p.Status == PaymentStatus.Pending ? p.QrPayload : null,
            p.QrMd5, p.ExpiresAt, p.PaidAt, b.Status);
}
