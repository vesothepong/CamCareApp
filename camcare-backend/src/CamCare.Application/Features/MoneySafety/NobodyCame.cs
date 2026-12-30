using CamCare.Application.Abstractions;
using CamCare.Application.Common;
using CamCare.Application.Features.Alerts;
using CamCare.Application.Features.Chat;
using CamCare.Application.Features.Marketplace;
using CamCare.Domain;
using CamCare.Domain.Bookings;
using CamCare.Domain.Messaging;

namespace CamCare.Application.Features.MoneySafety;

/// <summary>
/// The customer waited and nobody came. The provider is asked, because they may have done the job and only forgotten to
/// start it in the app. When they say it is right, or don't answer in time, everything goes back; when they say they came,
/// an admin decides.
/// </summary>
public sealed partial class ProblemHandler
{
    /// <summary>Written as the reason of the report. The apps show their own words for it.</summary>
    public const string NobodyCameText = "Nobody came.";

    /// <summary>Short: the customer is without their money and without the job.</summary>
    public static readonly TimeSpan NobodyCameAnswerTime = TimeSpan.FromHours(2);

    public async Task<Result<BookingMoneyView>> NobodyCameAsync(Guid bookingId, CancellationToken cancellationToken)
    {
        var (failure, booking, userId) = await LoadAsync(bookingId, cancellationToken);
        if (failure is not null)
        {
            return Guard.Fail<BookingMoneyView>(failure);
        }

        if (booking!.CustomerId != userId)
        {
            return Result.Fail<BookingMoneyView>(ErrorKind.Forbidden, "booking.customer_only", "Only the customer can report a problem.");
        }

        if ((await money.ListPaidPaymentsAsync(bookingId, cancellationToken)).Count == 0 || booking.Total is null)
        {
            return Result.Fail<BookingMoneyView>(ErrorKind.Conflict, "booking.payment_missing", "This booking has no payment on record. Contact CamCare support.");
        }

        var now = clock.UtcNow;
        booking.ReportNobodyCame(now);
        await unitOfWork.CheckpointAsync(cancellationToken);
        if (await money.OpenProblemAsync(bookingId, userId, ProblemKind.NobodyCame, NobodyCameText, now + NobodyCameAnswerTime, now, cancellationToken) is null)
        {
            return Result.Fail<BookingMoneyView>(ErrorKind.Conflict, "dispute.exists", "A problem was already reported for this booking.");
        }

        await chat.NoteAsync(booking, userId, "Says that nobody came.", null, now, cancellationToken);
        await audit.RecordAsync(userId, "problem.nobody_came", "booking", bookingId, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await chat.PublishAsync(cancellationToken);
        await alerts.BookingAsync(booking, BookingAlert.NobodyCame, cancellationToken);
        return await views.GetAsync(bookingId, cancellationToken);
    }

    /// <summary>The provider's answer: "that's right" settles it at once, "I came" goes to an admin with their words and a photo if they have one.</summary>
    public async Task<Result<BookingMoneyView>> AnswerNobodyCameAsync(Guid bookingId, bool came, string? text, byte[]? photo, CancellationToken cancellationToken)
    {
        var (failure, booking, userId) = await LoadAsync(bookingId, cancellationToken);
        if (failure is not null)
        {
            return Guard.Fail<BookingMoneyView>(failure);
        }

        if (booking!.ProviderId != userId)
        {
            return Result.Fail<BookingMoneyView>(ErrorKind.Forbidden, "booking.provider_only", "Only the provider of this booking can answer.");
        }

        if (await money.FindDisputeForBookingAsync(bookingId, cancellationToken) is not { IsOpen: true, Kind: ProblemKind.NobodyCame } problem)
        {
            return Result.Fail<BookingMoneyView>(ErrorKind.Conflict, "problem.not_open", "There is no question to answer on this booking any more.");
        }

        if (problem.ProviderResponse is not null)
        {
            return Result.Fail<BookingMoneyView>(ErrorKind.Conflict, "dispute.answered", "You already answered. CamCare decides now.");
        }

        var now = clock.UtcNow;
        if (!came)
        {
            return await CloseNobodyCameAsync(booking, problem, userId, "problem.nobody_came_agreed", now, cancellationToken)
                ? await views.GetAsync(bookingId, cancellationToken)
                : Result.Fail<BookingMoneyView>(ErrorKind.Conflict, "dispute.decided", "This problem was already decided.");
        }

        var words = (text ?? string.Empty).Trim();
        if (words.Length is < MinText or > MaxText)
        {
            return Result.Fail<BookingMoneyView>(ErrorKind.Validation, "problem.text", $"Say what happened in {MinText} to {MaxText} characters.");
        }

        return await WithPhotoAsync(photo, userId, bookingId, now, async attachmentId =>
        {
            await unitOfWork.CheckpointAsync(cancellationToken);
            if (!await money.RespondToDisputeAsync(problem.Id, words, now, cancellationToken))
            {
                return Result.Fail<BookingMoneyView>(ErrorKind.Conflict, "problem.not_open", "There is no question to answer on this booking any more.");
            }

            if (attachmentId is { } id)
            {
                await money.AddEvidenceAsync(problem.Id, id, cancellationToken);
            }

            await chat.NoteAsync(booking, userId, "Says that they came. CamCare decides.", null, now, cancellationToken);
            await audit.RecordAsync(userId, "problem.nobody_came_denied", "booking", bookingId, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            await chat.PublishAsync(cancellationToken);
            await alerts.BookingAsync(booking, BookingAlert.SaysTheyCame, cancellationToken);
            return await views.GetAsync(bookingId, cancellationToken);
        }, cancellationToken);
    }

    public Task<IReadOnlyList<Guid>> ListUnansweredNobodyCameAsync(CancellationToken cancellationToken) =>
        money.ListUnansweredNobodyCameAsync(clock.UtcNow, Bookings.LateJobsHandler.BatchSize, cancellationToken);

    /// <summary>No answer in time, for one job, in its own transaction: what the customer said stands. False when someone acted in the meantime.</summary>
    public async Task<bool> CloseUnansweredAsync(Guid bookingId, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        return await bookings.FindAsync(bookingId, cancellationToken) is { Status: BookingStatus.Disputed } booking
            && await money.FindDisputeForBookingAsync(bookingId, cancellationToken) is { IsOpen: true, Kind: ProblemKind.NobodyCame, ProviderResponse: null } problem
            && now >= problem.AnswerBy
            && await CloseNobodyCameAsync(booking, problem, null, "problem.nobody_came_unanswered", now, cancellationToken);
    }

    private async Task<bool> CloseNobodyCameAsync(Booking booking, DisputeRecord problem, Guid? agreedBy, string action, DateTimeOffset now, CancellationToken cancellationToken)
    {
        // Without an answer nobody decided: it is settled by what the customer reported, so it is written down as theirs.
        if (!await settlement.SettleAsync(booking, problem, ProblemFault.Provider, agreedBy ?? booking.CustomerId, null, unitOfWork, now, cancellationToken))
        {
            return false;
        }

        var refund = Conversation.Money(booking.Total ?? 0m, booking.Currency);
        await chat.NoteAsync(booking, booking.ProviderId, $"Didn't come. The customer gets the full {refund} back.", null, now, cancellationToken);
        await audit.RecordAsync(agreedBy, action, "booking", booking.Id, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await chat.PublishAsync(cancellationToken);
        await alerts.BookingAsync(booking, BookingAlert.NoShowRefund, cancellationToken);
        await alerts.BookingAsync(booking, BookingAlert.NoShowMarks, cancellationToken);
        await marks.AnnounceAsync(cancellationToken);
        return true;
    }
}
