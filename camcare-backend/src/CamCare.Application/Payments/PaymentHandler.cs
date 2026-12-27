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
    IExtraWorkRepository extras,
    PaymentConfirmer confirmer,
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

        return await StartAsync(booking, total, null, await payments.FindPendingForBookingAsync(bookingId, cancellationToken), userId, cancellationToken);
    }

    /// <summary>A code for the extra work the provider asked for during the job.</summary>
    public async Task<Result<PaymentView>> StartExtraKhqrAsync(Guid extraWorkId, CancellationToken cancellationToken)
    {
        if (Guard.SignedIn(user, out var userId) is { } denied)
        {
            return Guard.Fail<PaymentView>(denied);
        }

        var extra = await extras.FindAsync(extraWorkId, cancellationToken);
        var booking = extra is null ? null : await bookings.FindAsync(extra.BookingId, cancellationToken);
        if (extra is null || booking is null || !booking.IsParticipant(userId))
        {
            return Guard.NotFound<PaymentView>("extra_work");
        }

        if (booking.CustomerId != userId)
        {
            return Result.Fail<PaymentView>(ErrorKind.Forbidden, "payment.customer_only", "Only the customer pays for a booking.");
        }

        return extra.Status != ExtraWorkStatus.Asked || booking.Status != BookingStatus.InProgress
            ? Result.Fail<PaymentView>(ErrorKind.Conflict, "payment.not_due", "This extra work is not waiting for payment any more.")
            : await StartAsync(booking, extra.Amount, extra.Id, await payments.FindPendingForExtraAsync(extraWorkId, cancellationToken), userId, cancellationToken);
    }

    private async Task<Result<PaymentView>> StartAsync(Booking booking, decimal total, Guid? extraWorkId, Payment? open, Guid userId, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        if (open is not null && open.IsOpen(now))
        {
            // Asking twice returns the same code, so a double tap never creates two codes.
            return Result.Ok(View(open, booking));
        }

        if (open is not null)
        {
            // The code ran out. Look once more before replacing it: the customer may have paid it while Bakong did not
            // answer, and must not be asked to pay twice.
            try
            {
                if (await confirmer.ConfirmAsync(open, booking, cancellationToken) == ConfirmOutcome.Paid)
                {
                    return Result.Ok(View(open, booking));
                }
            }
            catch (GatewayUnavailableException)
            {
                return CannotConfirm();
            }
        }

        // The job's time is held for 15 minutes; extra work waits as long as the job lasts.
        var holdEnds = extraWorkId is null ? booking.StatusChangedAt + Booking.PaymentHold - SafetyMargin : now + CodeLifetime;
        var expiresAt = now + CodeLifetime < holdEnds ? now + CodeLifetime : holdEnds;
        if (expiresAt - now < TimeSpan.FromMinutes(1))
        {
            return Result.Fail<PaymentView>(ErrorKind.Conflict, "payment.hold_ending", "The time to pay for this booking has nearly run out. Ask the provider to book again.");
        }

        var code = Khqr.Build(new KhqrRequest(
            merchant.BakongAccountId,
            merchant.MerchantName,
            merchant.MerchantCity,
            total,
            booking.Currency,
            booking.Code,
            "CamCare",
            // A short random reference in the terminal field makes every code (and so its MD5) unique,
            // even two codes for the same booking made in the same millisecond.
            Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(),
            now,
            expiresAt));

        // Never hand out a code whose payment could not be confirmed (Bakong down, token wrong or expired): the customer
        // would pay and the booking would stay unpaid.
        try
        {
            await gateway.EnsureReadyAsync(cancellationToken);
        }
        catch (GatewayUnavailableException)
        {
            return CannotConfirm();
        }

        var payment = Payment.StartKhqr(booking.Id, new Money(total, booking.Currency), code.Payload, code.Md5, expiresAt, now, extraWorkId);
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
            try
            {
                await confirmer.ConfirmAsync(payment, booking, cancellationToken);
            }
            catch (GatewayUnavailableException)
            {
                // Bakong did not answer. Show the payment as it is; the app asks again in a few seconds.
            }
        }

        return Result.Ok(View(payment, booking));
    }

    private static Result<PaymentView> CannotConfirm() =>
        Result.Fail<PaymentView>(ErrorKind.Unavailable, "payment.unavailable",
            "Payments can't be confirmed right now, so please don't pay yet. If you already paid, your payment is safe: don't pay again. Try again in a few minutes.");

    private static PaymentView View(Payment p, Booking b) =>
        new(p.Id, b.Id, b.Code, p.Status, p.Amount, p.Currency,
            p.Status == PaymentStatus.Pending ? p.QrPayload : null,
            p.QrMd5, p.ExpiresAt, p.PaidAt, b.Status);
}
