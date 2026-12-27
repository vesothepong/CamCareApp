using CamCare.Application.Abstractions;
using CamCare.Application.Common;
using CamCare.Application.Features.Marketplace;
using CamCare.Application.Features.MoneySafety;
using CamCare.Domain;
using CamCare.Domain.Bookings;
using CamCare.Domain.Messaging;

namespace CamCare.Application.Features.Trust;

/// <summary>
/// After every job the customer is asked: "Did you pay the provider anything outside CamCare?" The provider never sees the
/// answer, nor that it was given. A yes goes into the admin's report queue, next to other reports about that provider.
/// </summary>
public sealed class OutsidePaymentHandler(ICurrentUser user, IBookingRepository bookings, IMoneyStore money, ITrustStore trust, BookingMoneyHandler views, IUnitOfWork unitOfWork, IClock clock)
{
    public const int MaxNote = 200;

    public static bool CanAsk(Booking booking, DateTimeOffset now) =>
        booking.Status == BookingStatus.Completed && now - booking.StatusChangedAt <= Booking.ReportWindow;

    public async Task<Result<BookingMoneyView>> AnswerAsync(Guid bookingId, bool paid, decimal? amount, string? note, CancellationToken cancellationToken)
    {
        if (Guard.SignedIn(user, out var userId) is { } denied)
        {
            return Guard.Fail<BookingMoneyView>(denied);
        }

        var booking = await bookings.FindAsync(bookingId, cancellationToken);
        if (booking is null || booking.CustomerId != userId)
        {
            return Guard.NotFound<BookingMoneyView>("booking");
        }

        var now = clock.UtcNow;
        if (!CanAsk(booking, now))
        {
            return Result.Fail<BookingMoneyView>(ErrorKind.Validation, "outside.not_now", "This question is for a job that was finished in the last 7 days.");
        }

        var words = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (paid && (amount is not > 0 || decimal.Round(amount.Value, 2) != amount))
        {
            return Result.Fail<BookingMoneyView>(ErrorKind.Validation, "outside.amount", "Say how much you paid, with at most two decimals.");
        }

        if (words is { Length: > MaxNote })
        {
            return Result.Fail<BookingMoneyView>(ErrorKind.Validation, "outside.note", $"Keep it to {MaxNote} characters.");
        }

        await unitOfWork.CheckpointAsync(cancellationToken);
        if (!await money.AddOutsidePaymentAsync(bookingId, paid, paid ? amount : null, paid ? words : null, now, cancellationToken))
        {
            return Result.Fail<BookingMoneyView>(ErrorKind.Conflict, "outside.answered", "You already answered this. Thank you.");
        }

        if (paid)
        {
            // Null when the customer already has an open report on this booking: the answer is kept anyway.
            var details = $"Paid {Conversation.Money(amount!.Value, booking.Currency)} outside CamCare" + (words is null ? "." : $": {words}");
            await trust.AddReportAsync(new NewReport(userId, booking.ProviderId, bookingId, null, ReportReason.PayOutside, details, now), cancellationToken);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await views.GetAsync(bookingId, cancellationToken);
    }
}
