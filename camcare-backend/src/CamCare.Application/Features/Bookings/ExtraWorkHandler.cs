using CamCare.Application.Abstractions;
using CamCare.Application.Common;
using CamCare.Application.Features.Alerts;
using CamCare.Application.Features.Chat;
using CamCare.Application.Features.Marketplace;
using CamCare.Application.Payments;
using CamCare.Domain;
using CamCare.Domain.Bookings;

namespace CamCare.Application.Features.Bookings;

/// <summary>An extra as both people see it, also inside the chat. <c>AlreadyPaid</c> is what the job cost so far, while the customer decides.</summary>
public sealed record ExtraWorkView(
    Guid Id, Guid BookingId, string Description, decimal Labor, decimal Parts, decimal Amount, string Currency,
    ExtraWorkStatus Status, decimal? AlreadyPaid, DateTimeOffset CreatedAt)
{
    public static ExtraWorkView From(ExtraWork e, Booking? booking) =>
        new(e.Id, e.BookingId, e.Description, e.LaborAmount, e.PartsAmount, e.Amount, e.Currency, e.Status,
            e.Status == ExtraWorkStatus.Asked ? booking?.Total : null, e.CreatedAt);
}

/// <summary>The extras of a booking, oldest first. The commission rate is only for the provider, to show what they receive.</summary>
public sealed record ExtraWorkListView(IReadOnlyList<ExtraWorkView> Items, decimal? CommissionRate);

/// <summary>
/// Extra work found during a job: the provider asks, the customer pays it in the app (see <see cref="PaymentHandler"/>) or
/// keeps only the first job. One question at a time.
/// </summary>
public sealed class ExtraWorkHandler(
    ICurrentUser user,
    IBookingRepository bookings,
    IExtraWorkRepository extras,
    IPaymentRepository payments,
    PaymentConfirmer confirmer,
    IProviderDirectory directory,
    IAuditLog audit,
    BookingChatPoster chat,
    IUnitOfWork unitOfWork,
    IAlerts alerts,
    IClock clock)
{
    public const string DeclinedNote = "Only the first job, no extra work.";
    public const string WithdrawnNote = "Took back the extra work.";

    public async Task<Result<ExtraWorkListView>> ListAsync(Guid bookingId, CancellationToken cancellationToken)
    {
        var (failure, booking, userId) = await LoadAsync(bookingId, cancellationToken);
        if (failure is not null)
        {
            return Guard.Fail<ExtraWorkListView>(failure);
        }

        var items = await extras.ListAsync(bookingId, cancellationToken);
        return Result.Ok(new ExtraWorkListView(items.Select(e => ExtraWorkView.From(e, booking)).ToList(), booking!.ProviderId == userId ? booking.CommissionRate : null));
    }

    public async Task<Result<ExtraWorkView>> AskAsync(Guid bookingId, string? description, decimal labor, decimal parts, CancellationToken cancellationToken)
    {
        var (failure, booking, userId) = await LoadAsync(bookingId, cancellationToken);
        if (failure is not null)
        {
            return Guard.Fail<ExtraWorkView>(failure);
        }

        if (booking!.ProviderId != userId)
        {
            return Result.Fail<ExtraWorkView>(ErrorKind.Forbidden, "booking.provider_only", "Only the provider of this booking can do this.");
        }

        var (notVerified, _) = await Guard.VerifiedProviderAsync(user, directory, cancellationToken);
        if (notVerified is not null)
        {
            return Guard.Fail<ExtraWorkView>(notVerified);
        }

        var before = await extras.ListAsync(bookingId, cancellationToken);
        if (before.Any(e => e.Status == ExtraWorkStatus.Asked))
        {
            return Result.Fail<ExtraWorkView>(ErrorKind.Conflict, "extra.waiting", "The customer still has to answer the extra work you asked for.");
        }

        if (before.Count(e => e.Status != ExtraWorkStatus.Withdrawn) >= ExtraWork.MaxPerBooking)
        {
            return Result.Fail<ExtraWorkView>(ErrorKind.Conflict, "extra.limit", $"You already asked {ExtraWork.MaxPerBooking} times on this job. For more work, the customer can send a new request.");
        }

        var now = clock.UtcNow;
        var extra = ExtraWork.Ask(booking, description, labor, parts, now);
        await extras.AddAsync(extra, cancellationToken);
        await chat.ExtraCardAsync(booking, extra, now, cancellationToken);
        await audit.RecordAsync(userId, "extra_work.asked", "booking", booking.Id, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await chat.PublishAsync(cancellationToken);
        await alerts.BookingAsync(booking, BookingAlert.ExtraAsked, cancellationToken, extra.Amount);
        return Result.Ok(ExtraWorkView.From(extra, booking));
    }

    /// <summary>"Only do the first job". If the customer paid a moment ago, the payment counts and the extra stays.</summary>
    public async Task<Result<ExtraWorkView>> DeclineAsync(Guid extraId, CancellationToken cancellationToken)
    {
        var (failure, extra, booking, userId) = await LoadExtraAsync(extraId, cancellationToken);
        if (failure is not null)
        {
            return Guard.Fail<ExtraWorkView>(failure);
        }

        if (booking!.CustomerId != userId)
        {
            return Result.Fail<ExtraWorkView>(ErrorKind.Forbidden, "booking.customer_only", "Only the customer can answer the extra work.");
        }

        if (extra!.Status == ExtraWorkStatus.Asked && await payments.FindPendingForExtraAsync(extraId, cancellationToken) is { } pending)
        {
            try
            {
                if (await confirmer.ConfirmAsync(pending, booking, cancellationToken) == ConfirmOutcome.Paid)
                {
                    return Result.Ok(ExtraWorkView.From(extra, booking));
                }
            }
            catch (GatewayUnavailableException)
            {
                return Result.Fail<ExtraWorkView>(ErrorKind.Unavailable, "payment.unavailable", "We can't check your payment right now. Try again in a few minutes.");
            }
        }

        var now = clock.UtcNow;
        extra.Decline(now);
        return await ClosedAsync(extra, booking, userId, DeclinedNote, "extra_work.declined", BookingAlert.ExtraDeclined, now, cancellationToken);
    }

    public async Task<Result<ExtraWorkView>> WithdrawAsync(Guid extraId, CancellationToken cancellationToken)
    {
        var (failure, extra, booking, userId) = await LoadExtraAsync(extraId, cancellationToken);
        if (failure is not null)
        {
            return Guard.Fail<ExtraWorkView>(failure);
        }

        if (booking!.ProviderId != userId)
        {
            return Result.Fail<ExtraWorkView>(ErrorKind.Forbidden, "booking.provider_only", "Only the provider of this booking can do this.");
        }

        var now = clock.UtcNow;
        if (extra!.Status == ExtraWorkStatus.Asked && await payments.FindPendingForExtraAsync(extraId, cancellationToken) is { } pending && pending.IsOpen(now))
        {
            return Result.Fail<ExtraWorkView>(ErrorKind.Conflict, "extra.paying", "The customer is paying for it right now. Wait a few minutes, then try again.");
        }

        extra.Withdraw(now);
        return await ClosedAsync(extra, booking, userId, WithdrawnNote, "extra_work.withdrawn", null, now, cancellationToken);
    }

    private async Task<Result<ExtraWorkView>> ClosedAsync(ExtraWork extra, Booking booking, Guid userId, string note, string action, BookingAlert? alert, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await chat.NoteAsync(booking, userId, note, null, now, cancellationToken);
        await audit.RecordAsync(userId, action, "booking", booking.Id, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await chat.PublishAsync(cancellationToken);
        if (alert is { } happened)
        {
            await alerts.BookingAsync(booking, happened, cancellationToken, extra.Amount);
        }

        return Result.Ok(ExtraWorkView.From(extra, booking));
    }

    private async Task<(Failure? Failure, ExtraWork? Extra, Booking? Booking, Guid UserId)> LoadExtraAsync(Guid extraId, CancellationToken cancellationToken)
    {
        var extra = await extras.FindAsync(extraId, cancellationToken);
        var (failure, booking, userId) = await LoadAsync(extra?.BookingId ?? Guid.Empty, cancellationToken);
        return (failure, extra, booking, userId);
    }

    private async Task<(Failure? Failure, Booking? Booking, Guid UserId)> LoadAsync(Guid bookingId, CancellationToken cancellationToken)
    {
        if (Guard.SignedIn(user, out var userId) is { } denied)
        {
            return (denied, null, Guid.Empty);
        }

        var booking = await bookings.FindAsync(bookingId, cancellationToken);
        return booking is null || !booking.IsParticipant(userId)
            ? (new Failure(ErrorKind.NotFound, "booking.not_found", "That booking does not exist."), null, userId)
            : (null, booking, userId);
    }
}
