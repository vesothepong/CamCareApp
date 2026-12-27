using CamCare.Application.Abstractions;
using CamCare.Application.Common;
using CamCare.Application.Features.Alerts;
using CamCare.Application.Features.Bookings;
using CamCare.Application.Features.Chat;
using CamCare.Domain;
using CamCare.Domain.Bookings;
using CamCare.Domain.Common;
using CamCare.Domain.Messaging;
using CamCare.Domain.Payments;

namespace CamCare.Application.Payments;

public enum ConfirmOutcome { StillPending, Paid, Expired, Rejected, PaidAfterBookingEnded }

/// <summary>
/// Asks the gateway about one pending payment and applies the answer. Used when the app asks for a payment,
/// and by the background checker for payments nobody is looking at.
/// </summary>
public sealed class PaymentConfirmer(
    IKhqrGateway gateway,
    IPaymentRepository payments,
    KhqrMerchant merchant,
    IAuditLog audit,
    IUnitOfWork unitOfWork,
    IAlerts alerts,
    IClock clock,
    IBookingRepository bookings,
    IExtraWorkRepository extras,
    BookingChatPoster chat)
{
    public async Task<ConfirmOutcome> ConfirmAsync(Payment payment, Booking booking, CancellationToken cancellationToken)
    {
        if (payment.Status != PaymentStatus.Pending || payment.QrMd5 is null)
        {
            return ConfirmOutcome.StillPending;
        }

        // The gateway is asked even after the code expired: a transfer made just before the end still counts.
        // Only a real "not paid" after the end closes the payment.
        var lastLook = !payment.IsOpen(clock.UtcNow);
        var check = await gateway.CheckAsync(payment.QrMd5, lastLook, cancellationToken);
        var now = clock.UtcNow;

        if (!check.Paid)
        {
            if (!lastLook || !check.Asked)
            {
                return ConfirmOutcome.StillPending;
            }

            payment.Fail();
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return ConfirmOutcome.Expired;
        }

        var reference = string.IsNullOrWhiteSpace(check.TransactionRef) ? "md5:" + payment.QrMd5 : check.TransactionRef;
        await payments.AddEventAsync(PaymentEvent.Record(payment.Id, $"{payment.Gateway}:{reference}", check.RawJson ?? "{}", now), cancellationToken);

        // Money arrived but not as asked (other amount, other currency, or another account). It never pays the booking:
        // the payment fails and staff refund the transfer. The customer can make a new code while the booking still waits.
        var toOtherAccount = check.ToAccount is { Length: > 0 } to && !string.Equals(to, merchant.BakongAccountId, StringComparison.OrdinalIgnoreCase);
        if (!payment.Matches(check.Amount ?? 0m, check.Currency) || toOtherAccount)
        {
            payment.Fail();
            await audit.RecordAsync(null, "payment.rejected_needs_refund", "payment", payment.Id, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return ConfirmOutcome.Rejected;
        }

        payment.Succeed(reference, check.Amount!.Value, check.Currency!, now);

        // The database lets a booking become paid only once a succeeded payment is saved,
        // so the payment is written first, then the booking and the ledger, in one transaction.
        await unitOfWork.CheckpointAsync(cancellationToken);

        if (payment.ExtraWorkId is { } extraId)
        {
            return await ExtraPaidAsync(payment, extraId, booking, now, cancellationToken);
        }

        if (booking.Status != BookingStatus.PaymentPending)
        {
            // The booking expired or was cancelled before the transfer was seen. Keep the money on record for a refund.
            await audit.RecordAsync(null, "payment.after_booking_ended_needs_refund", "payment", payment.Id, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return ConfirmOutcome.PaidAfterBookingEnded;
        }

        booking.MarkPaid(hasSucceededPayment: true, now);
        await payments.AddLedgerEntriesAsync(LedgerEntry.ForBookingPayment(payment, booking.ProviderId, booking.CommissionAmount ?? 0m, now), cancellationToken);
        await audit.RecordAsync(null, "payment.succeeded", "payment", payment.Id, cancellationToken);
        if (booking.BookingType == BookingType.QuoteBased)
        {
            await chat.NoteAsync(booking, booking.CustomerId, $"Paid {Conversation.Money(payment.Amount, payment.Currency)} in CamCare. The provider can now see the address.", booking.AcceptedVersionId, now, cancellationToken);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        await chat.PublishAsync(cancellationToken);
        await alerts.BookingAsync(booking, BookingAlert.Paid, cancellationToken);
        try
        {
            await TakenTimes.CloseAsync(bookings, unitOfWork, alerts, chat, now, cancellationToken);
            await ChosenProviders.CloseOthersAsync(bookings, unitOfWork, alerts, chat, now, cancellationToken);
        }
        catch (DataConflictException)
        {
            // Someone changed one of those requests at the same moment. The payment is safe already, and the
            // once-a-minute job closes what is left.
        }

        return ConfirmOutcome.Paid;
    }

    /// <summary>Extra work joins the job it belongs to: its total, the provider's earnings and CamCare's commission.</summary>
    private async Task<ConfirmOutcome> ExtraPaidAsync(Payment payment, Guid extraId, Booking booking, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var extra = await extras.FindAsync(extraId, cancellationToken);
        if (extra is not { Status: ExtraWorkStatus.Asked } || booking.Status != BookingStatus.InProgress)
        {
            // Answered another way, or the job ended, before the transfer was seen. Keep the money on record for a refund.
            await audit.RecordAsync(null, "payment.after_extra_closed_needs_refund", "payment", payment.Id, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return ConfirmOutcome.PaidAfterBookingEnded;
        }

        var commission = booking.AddPaidExtra(new Money(extra.Amount, extra.Currency), new Money(extra.LaborAmount, extra.Currency));
        extra.MarkPaid(commission, now);
        await payments.AddLedgerEntriesAsync(LedgerEntry.ForBookingPayment(payment, booking.ProviderId, commission, now), cancellationToken);
        await audit.RecordAsync(null, "payment.extra_succeeded", "payment", payment.Id, cancellationToken);
        await chat.NoteAsync(booking, booking.CustomerId, $"Paid {Conversation.Money(payment.Amount, payment.Currency)} for the extra work. The provider can start it.", null, now, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await chat.PublishAsync(cancellationToken);
        await alerts.BookingAsync(booking, BookingAlert.ExtraPaid, cancellationToken, payment.Amount);
        return ConfirmOutcome.Paid;
    }
}

/// <summary>The background checker's job: every pending payment, oldest first, one at a time.</summary>
public sealed class CheckPendingPaymentsHandler(IPaymentRepository payments, IBookingRepository bookings, PaymentConfirmer confirmer)
{
    public const int BatchSize = 50;

    /// <summary>Ids of pending payments to check. Each is then confirmed on its own, so one failure never blocks the rest.</summary>
    public async Task<IReadOnlyList<Guid>> ListAsync(CancellationToken cancellationToken) =>
        (await payments.ListPendingAsync(BatchSize, cancellationToken)).Select(p => p.Id).ToList();

    public async Task<ConfirmOutcome> ConfirmOneAsync(Guid paymentId, CancellationToken cancellationToken)
    {
        var payment = await payments.FindAsync(paymentId, cancellationToken);
        var booking = payment is null ? null : await bookings.FindAsync(payment.BookingId, cancellationToken);
        return payment is null || booking is null ? ConfirmOutcome.StillPending : await confirmer.ConfirmAsync(payment, booking, cancellationToken);
    }
}
