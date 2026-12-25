using CamCare.Application.Abstractions;
using CamCare.Application.Common;
using CamCare.Application.Features.Alerts;
using CamCare.Application.Features.Chat;
using CamCare.Application.Features.Marketplace;
using CamCare.Domain;
using CamCare.Domain.Bookings;
using CamCare.Domain.Common;
using CamCare.Domain.Quotations;

namespace CamCare.Application.Features.Bookings;

public sealed record QuotationLineInput(LineKind Kind, string Description, decimal Quantity, decimal UnitPrice);

/// <summary>For the quotation form. <c>ClashStart</c> and <c>ClashEnd</c> are the provider's other job at that time, if there is one.</summary>
public sealed record QuotationCheckView(decimal CommissionRate, DateTimeOffset? ClashStart, DateTimeOffset? ClashEnd);

public sealed record SendQuotationCommand(IReadOnlyList<QuotationLineInput> Lines, DateTimeOffset ValidUntil, string? Note, DateTimeOffset ProposedStart, DateTimeOffset ProposedEnd);

public enum QuotationDecision { Accept, RequestRevision, Reject }

/// <summary>
/// Every step of a booking after the request (use cases UC-06 to UC-12). Each step checks who is acting:
/// the provider accepts, inspects, quotes, starts and finishes; the customer decides on quotations and confirms.
/// </summary>
public sealed class BookingLifecycleHandler(
    ICurrentUser user,
    IBookingRepository bookings,
    IQuotationRepository quotations,
    ICatalogRepository catalog,
    IProviderDirectory directory,
    ICommissionRates commissions,
    IAuditLog audit,
    BookingChatPoster chat,
    IUnitOfWork unitOfWork,
    IAlerts alerts,
    IClock clock)
{
    public const int MaxPageSize = 50;

    // ---------- Reading ----------

    public async Task<Result<BookingView>> GetAsync(Guid bookingId, CancellationToken cancellationToken)
    {
        var (failure, booking, viewer) = await LoadForParticipantAsync(bookingId, cancellationToken);
        return failure is not null ? Guard.Fail<BookingView>(failure) : Result.Ok(BookingView.For(booking!, viewer));
    }

    public async Task<Result<(IReadOnlyList<BookingView> Items, int Total)>> ListAsync(bool asProvider, BookingStatus? status, int page, int pageSize, CancellationToken cancellationToken)
    {
        if (Guard.SignedIn(user, out var userId) is { } denied)
        {
            return Guard.Fail<(IReadOnlyList<BookingView>, int)>(denied);
        }

        if (page < 1 || pageSize is < 1 or > MaxPageSize)
        {
            return Result.Fail<(IReadOnlyList<BookingView>, int)>(ErrorKind.Validation, "list.paging", $"Use a page of 1 or more and a page size from 1 to {MaxPageSize}.");
        }

        var (items, total) = await bookings.ListAsync(new BookingListQuery(userId, asProvider, status, page, pageSize), cancellationToken);
        return Result.Ok<(IReadOnlyList<BookingView>, int)>((items.Select(b => BookingView.For(b, userId)).ToList(), total));
    }

    public async Task<Result<QuotationView>> GetQuotationAsync(Guid bookingId, CancellationToken cancellationToken)
    {
        var (failure, _, _) = await LoadForParticipantAsync(bookingId, cancellationToken);
        if (failure is not null)
        {
            return Guard.Fail<QuotationView>(failure);
        }

        var quotation = await quotations.FindByBookingAsync(bookingId, cancellationToken);
        return quotation is null ? Guard.NotFound<QuotationView>("quotation") : Result.Ok(QuotationView.From(quotation));
    }

    // ---------- Provider steps ----------

    public Task<Result<BookingView>> AcceptAsync(Guid bookingId, CancellationToken cancellationToken) =>
        AsProviderAsync(bookingId, "booking.accepted", BookingAlert.Accepted, async (booking, now) =>
        {
            if (booking.Slot is { } slot && slot.Start <= now)
            {
                throw new DomainException("booking.slot_past", "The requested time has passed. Decline and ask the customer to book again.");
            }

            // The database refuses two jobs at one time whatever happens; asking first gives an answer the provider can act on.
            if (booking is { BookingType: BookingType.FixedPrice, Slot: { } time }
                && (await bookings.ListHoldingRangesAsync(booking.ProviderId, time.Start, time.End, cancellationToken)).Count > 0)
            {
                throw new DataConflictException("booking.time_held", "You already accepted another customer for this time. If they don't pay within 15 minutes, you can accept this one.");
            }

            var service = await catalog.FindServiceAsync(booking.ServiceId, cancellationToken)
                ?? throw new DomainException("service.not_found", "The service of this booking no longer exists.");
            var rate = await commissions.GetRateAsync(booking.ProviderId, service.CategoryId, now, cancellationToken);
            booking.Accept(now);
            if (booking.BookingType == BookingType.FixedPrice)
            {
                // The database records every status step and allows no jump from requested to payment_pending,
                // so "accepted" is written first. Both writes stay in one transaction.
                await unitOfWork.CheckpointAsync(cancellationToken);
                booking.AgreeFixedPrice(service.BasePrice, rate, now);
            }
        }, cancellationToken);

    public Task<Result<BookingView>> DeclineAsync(Guid bookingId, string reason, CancellationToken cancellationToken) =>
        AsProviderAsync(bookingId, "booking.declined", BookingAlert.Declined, (booking, now) =>
        {
            booking.Decline(reason, now);
            return Task.CompletedTask;
        }, cancellationToken);

    /// <summary>
    /// The provider chooses a visit time. The customer's own time is booked at once; any other time, and any change of a
    /// booked visit, is only a question: the old time counts until the customer accepts the new one.
    /// </summary>
    public async Task<Result<BookingView>> ScheduleInspectionAsync(Guid bookingId, DateTimeOffset start, DateTimeOffset end, string? reason, CancellationToken cancellationToken)
    {
        Booking? visited = null;
        var booked = false;
        var result = await AsProviderAsync(bookingId, "booking.visit_time_chosen", null, async (booking, now) =>
        {
            visited = booking;
            var time = new TimeRange(start, end);
            var asked = AlertTexts.Time(time.Start, khmer: false);
            var old = AlertTexts.Time(booking.ScheduledStart, khmer: false);
            var changing = booking.Status == BookingStatus.InspectionScheduled;
            booked = booking.ProposeVisit(time, reason, now);
            var note = booked ? $"Visit booked: {asked}."
                : changing ? $"Asked to move the visit from {old} to {asked}."
                : $"Asked to visit on {asked} instead of {old}.";
            await chat.NoteAsync(booking, booking.ProviderId, booking.ProposedVisitReason is { } why ? $"{note} Reason: {why}" : note, null, now, cancellationToken);
        }, cancellationToken);

        if (result.IsSuccess)
        {
            await chat.PublishAsync(cancellationToken);
            await alerts.BookingAsync(visited!, booked ? BookingAlert.VisitBooked : BookingAlert.VisitTimeAsked, cancellationToken);
        }

        return result;
    }

    /// <summary>The customer accepts the visit time the provider asked for, or keeps things as they are.</summary>
    public async Task<Result<BookingView>> AnswerVisitAsync(Guid bookingId, DateTimeOffset start, bool accept, CancellationToken cancellationToken)
    {
        var (failure, booking, userId) = await LoadForParticipantAsync(bookingId, cancellationToken);
        if (failure is not null)
        {
            return Guard.Fail<BookingView>(failure);
        }

        if (booking!.CustomerId != userId)
        {
            return Result.Fail<BookingView>(ErrorKind.Forbidden, "booking.customer_only", "Only the customer can answer this.");
        }

        var now = clock.UtcNow;
        booking.AnswerVisit(start.ToUniversalTime(), accept, now);
        var time = AlertTexts.Time(booking.ScheduledStart, khmer: false);
        await chat.NoteAsync(booking, userId, accept ? $"Accepted the visit time: {time}." : $"Can't do the new time. It stays {time}.", null, now, cancellationToken);
        await audit.RecordAsync(userId, accept ? "booking.visit_time_accepted" : "booking.visit_time_kept", "booking", booking.Id, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await chat.PublishAsync(cancellationToken);
        await alerts.BookingAsync(booking, accept ? BookingAlert.VisitTimeAccepted : BookingAlert.VisitTimeKept, cancellationToken);
        if (accept)
        {
            await alerts.BookingAsync(booking, BookingAlert.VisitBooked, cancellationToken);
        }

        return Result.Ok(BookingView.For(booking, userId));
    }

    /// <summary>
    /// While the provider writes a quotation: the commission rate, to show what they receive, and whether they already have
    /// a job at the time they chose. That is a warning only: an unpaid job may still fall away before the customer accepts.
    /// </summary>
    public async Task<Result<QuotationCheckView>> CheckQuotationAsync(Guid bookingId, DateTimeOffset start, DateTimeOffset end, CancellationToken cancellationToken)
    {
        var (failure, booking, userId) = await LoadForParticipantAsync(bookingId, cancellationToken);
        if (failure is not null)
        {
            return Guard.Fail<QuotationCheckView>(failure);
        }

        if (booking!.ProviderId != userId)
        {
            return Result.Fail<QuotationCheckView>(ErrorKind.Forbidden, "booking.provider_only", "Only the provider of this booking can do this.");
        }

        var service = await catalog.FindServiceAsync(booking.ServiceId, cancellationToken)
            ?? throw new DomainException("service.not_found", "The service of this booking no longer exists.");
        var rate = await commissions.GetRateAsync(booking.ProviderId, service.CategoryId, clock.UtcNow, cancellationToken);
        var time = new TimeRange(start, end);
        var clash = (await bookings.ListHoldingRangesAsync(booking.ProviderId, time.Start, time.End, cancellationToken)).OrderBy(r => r.Start).Take(1).ToList();
        return Result.Ok(clash.Count == 0
            ? new QuotationCheckView(rate, null, null)
            : new QuotationCheckView(rate, clash[0].Start, clash[0].End));
    }

    public async Task<Result<QuotationView>> SendQuotationAsync(Guid bookingId, SendQuotationCommand command, CancellationToken cancellationToken)
    {
        Quotation? result = null;
        Booking? quoted = null;
        decimal sentTotal = 0m;
        var outcome = await AsProviderAsync(bookingId, "quotation.sent", null, async (booking, now) =>
        {
            if (booking.Status is not (BookingStatus.Accepted or BookingStatus.InspectionScheduled or BookingStatus.Quoted))
            {
                throw new DomainException("quotation.wrong_status", "A quotation can be sent after accepting the request and before payment.");
            }

            var quotation = await quotations.FindByBookingAsync(bookingId, cancellationToken);
            if (quotation is null)
            {
                quotation = new Quotation(bookingId, now);
                await quotations.AddAsync(quotation, cancellationToken);
            }

            var lines = command.Lines.Select(l => new QuotationLine(l.Kind, l.Description, l.Quantity, new Money(l.UnitPrice, booking.Currency))).ToList();
            var version = quotation.AddVersion(lines, command.ValidUntil, command.Note, now, new TimeRange(command.ProposedStart, command.ProposedEnd));
            booking.MarkQuoted(now);

            // The card goes into the booking chat in the same save, so the quotation and its card exist together.
            await chat.CardAsync(booking, version, now, cancellationToken);
            result = quotation;
            quoted = booking;
            sentTotal = version.Total.Amount;
        }, cancellationToken);

        if (!outcome.IsSuccess)
        {
            return Guard.Fail<QuotationView>(outcome.Failure!);
        }

        await chat.PublishAsync(cancellationToken);
        await alerts.BookingAsync(quoted!, BookingAlert.QuotationSent, cancellationToken, sentTotal);
        return Result.Ok(QuotationView.From(result!));
    }

    public Task<Result<BookingView>> StartAsync(Guid bookingId, CancellationToken cancellationToken) =>
        AsProviderAsync(bookingId, "booking.started", BookingAlert.Started, (booking, now) =>
        {
            booking.Start(now);
            return Task.CompletedTask;
        }, cancellationToken);

    public Task<Result<BookingView>> MarkDoneAsync(Guid bookingId, CancellationToken cancellationToken) =>
        AsProviderAsync(bookingId, "booking.done", BookingAlert.Done, (booking, now) =>
        {
            booking.MarkDone(now);
            return Task.CompletedTask;
        }, cancellationToken);

    // ---------- Customer steps ----------

    public async Task<Result<BookingView>> DecideQuotationAsync(Guid bookingId, Guid versionId, QuotationDecision decision, CancellationToken cancellationToken)
    {
        var (failure, booking, customerId) = await LoadForParticipantAsync(bookingId, cancellationToken);
        if (failure is not null)
        {
            return Guard.Fail<BookingView>(failure);
        }

        if (booking!.CustomerId != customerId)
        {
            return Result.Fail<BookingView>(ErrorKind.Forbidden, "booking.customer_only", "Only the customer can decide on a quotation.");
        }

        if (booking.Status != BookingStatus.Quoted)
        {
            return Result.Fail<BookingView>(ErrorKind.Validation, "quotation.wrong_status", "There is no quotation waiting for a decision.");
        }

        var quotation = await quotations.FindByBookingAsync(bookingId, cancellationToken);
        if (quotation is null)
        {
            return Guard.NotFound<BookingView>("quotation");
        }

        var now = clock.UtcNow;
        var decided = quotation.Versions.FirstOrDefault(v => v.Id == versionId);
        string action;
        string note;
        BookingAlert alert;
        switch (decision)
        {
            case QuotationDecision.Accept:
                var version = quotation.Accept(versionId, now);
                var service = await catalog.FindServiceAsync(booking.ServiceId, cancellationToken)
                    ?? throw new DomainException("service.not_found", "The service of this booking no longer exists.");
                var rate = await commissions.GetRateAsync(booking.ProviderId, service.CategoryId, now, cancellationToken);
                // Commission is taken on labour, inspection and extras; parts and materials pass through without commission.
                var commissionBase = version.Lines.Where(l => l.Kind != LineKind.Material).Aggregate(Money.Zero(version.Currency), (sum, l) => sum + l.Amount);
                booking.AgreePrice(version.Total, rate, version.Id, version.ProposedSlot, now, commissionBase);
                action = "quotation.accepted";
                alert = BookingAlert.QuotationAccepted;
                note = $"Accepted the quotation (version {version.VersionNo}).";
                break;
            case QuotationDecision.RequestRevision:
                quotation.RequestRevision(versionId);
                action = "quotation.revision_requested";
                alert = BookingAlert.RevisionRequested;
                note = $"Asked for a new price (version {decided?.VersionNo}).";
                break;
            default:
                quotation.Reject(versionId);
                booking.RejectQuotation(now);
                action = "quotation.rejected";
                alert = BookingAlert.QuotationDeclined;
                note = $"Declined the quotation (version {decided?.VersionNo}).";
                break;
        }

        await chat.NoteAsync(booking, customerId, note, versionId, now, cancellationToken);
        await audit.RecordAsync(customerId, action, "booking", booking.Id, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await chat.PublishAsync(cancellationToken);
        await alerts.BookingAsync(booking, alert, cancellationToken);
        return Result.Ok(BookingView.For(booking, customerId));
    }

    public async Task<Result<BookingView>> ConfirmAsync(Guid bookingId, CancellationToken cancellationToken)
    {
        var (failure, booking, customerId) = await LoadForParticipantAsync(bookingId, cancellationToken);
        if (failure is not null)
        {
            return Guard.Fail<BookingView>(failure);
        }

        if (booking!.CustomerId != customerId)
        {
            return Result.Fail<BookingView>(ErrorKind.Forbidden, "booking.customer_only", "Only the customer can confirm the job.");
        }

        booking.Confirm(clock.UtcNow);
        await audit.RecordAsync(customerId, "booking.confirmed", "booking", booking.Id, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await alerts.BookingAsync(booking, BookingAlert.Confirmed, cancellationToken);
        return Result.Ok(BookingView.For(booking, customerId));
    }

    // ---------- Either side ----------

    public async Task<Result<BookingView>> CancelAsync(Guid bookingId, string reason, CancellationToken cancellationToken)
    {
        var (failure, booking, userId) = await LoadForParticipantAsync(bookingId, cancellationToken);
        if (failure is not null)
        {
            return Guard.Fail<BookingView>(failure);
        }

        booking!.Cancel(reason, booking.ProviderId == userId, clock.UtcNow);
        await audit.RecordAsync(userId, "booking.cancelled", "booking", booking.Id, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await alerts.BookingAsync(booking, booking.CustomerId == userId ? BookingAlert.CancelledByCustomer : BookingAlert.CancelledByProvider, cancellationToken);
        return Result.Ok(BookingView.For(booking, userId));
    }

    // ---------- Shared ----------

    private async Task<(Failure? Failure, Booking? Booking, Guid UserId)> LoadForParticipantAsync(Guid bookingId, CancellationToken cancellationToken)
    {
        if (Guard.SignedIn(user, out var userId) is { } denied)
        {
            return (denied, null, Guid.Empty);
        }

        var booking = await bookings.FindAsync(bookingId, cancellationToken);

        // Someone who is not a participant gets the same answer as for a booking that does not exist, so ids reveal nothing.
        return booking is null || !booking.IsParticipant(userId)
            ? (new Failure(ErrorKind.NotFound, "booking.not_found", "That booking does not exist."), null, userId)
            : (null, booking, userId);
    }

    private async Task<Result<BookingView>> AsProviderAsync(Guid bookingId, string action, BookingAlert? alert, Func<Booking, DateTimeOffset, Task> step, CancellationToken cancellationToken)
    {
        var (failure, booking, userId) = await LoadForParticipantAsync(bookingId, cancellationToken);
        if (failure is not null)
        {
            return Guard.Fail<BookingView>(failure);
        }

        if (booking!.ProviderId != userId)
        {
            return Result.Fail<BookingView>(ErrorKind.Forbidden, "booking.provider_only", "Only the provider of this booking can do this.");
        }

        var (notVerified, _) = await Guard.VerifiedProviderAsync(user, directory, cancellationToken);
        if (notVerified is not null)
        {
            return Guard.Fail<BookingView>(notVerified);
        }

        await step(booking, clock.UtcNow);
        await audit.RecordAsync(userId, action, "booking", booking.Id, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        if (alert is { } happened)
        {
            await alerts.BookingAsync(booking, happened, cancellationToken);
        }
        return Result.Ok(BookingView.For(booking, userId));
    }
}

/// <summary>
/// Run every minute by a background job: applies the time limits that free slots and close stale bookings, and reminds
/// providers 30 minutes before an unanswered request expires.
/// </summary>
public sealed class ProcessTimeoutsHandler(IBookingRepository bookings, IUnitOfWork unitOfWork, IAlerts alerts, IClock clock)
{
    public const int BatchSize = 200;

    public static readonly TimeSpan ReminderBefore = TimeSpan.FromMinutes(30);

    public async Task<int> HandleAsync(CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        var due = await bookings.ListDueForTimeoutAsync(now, BatchSize, cancellationToken);
        var before = due.ToDictionary(b => b.Id, b => b.Status);
        var changed = due.Where(booking => booking.ApplyTimeout(now)).ToList();
        if (changed.Count > 0)
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        foreach (var booking in changed)
        {
            if (before[booking.Id] == BookingStatus.Requested)
            {
                await alerts.BookingAsync(booking, BookingAlert.Expired, cancellationToken);
            }
            else if (booking.Status == BookingStatus.Completed)
            {
                await alerts.BookingAsync(booking, BookingAlert.Confirmed, cancellationToken);
            }
        }

        // Still waiting, with half an hour or less to answer: one reminder (the alert service sends each once).
        foreach (var booking in due.Where(b => b.Status == BookingStatus.Requested && b.RespondBy - now <= ReminderBefore))
        {
            await alerts.BookingAsync(booking, BookingAlert.Reminder, cancellationToken);
        }

        // Normally closed the moment the other booking is paid; this catches any that were missed.
        var closed = await TakenTimes.CloseAsync(bookings, unitOfWork, alerts, now, cancellationToken);
        return changed.Count + closed;
    }
}
