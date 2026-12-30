using CamCare.Application.Abstractions;
using CamCare.Application.Common;
using CamCare.Application.Features.Alerts;
using CamCare.Application.Features.Chat;
using CamCare.Application.Features.Marketplace;
using CamCare.Domain;
using CamCare.Domain.Bookings;
using CamCare.Domain.Common;
using CamCare.Domain.Messaging;
using CamCare.Domain.Quotations;

namespace CamCare.Application.Features.Bookings;

public sealed record QuotationLineInput(LineKind Kind, string Description, decimal Quantity, decimal UnitPrice);

/// <summary>For the quotation form. <c>ClashStart</c> and <c>ClashEnd</c> are the provider's other job at that time, if there is one.</summary>
public sealed record QuotationCheckView(decimal CommissionRate, DateTimeOffset? ClashStart, DateTimeOffset? ClashEnd);

public sealed record SendQuotationCommand(IReadOnlyList<QuotationLineInput> Lines, DateTimeOffset ValidUntil, string? Note, DateTimeOffset ProposedStart, DateTimeOffset ProposedEnd);

public enum QuotationDecision { Accept, RequestRevision, Reject }

/// <summary>
/// Every step of a booking after the request (use cases UC-06 to UC-12). Each step checks who is acting:
/// the provider accepts or sends a price, starts and finishes; the customer decides on the price and confirms.
/// </summary>
public sealed class BookingLifecycleHandler(
    ICurrentUser user,
    IBookingRepository bookings,
    IQuotationRepository quotations,
    ICatalogRepository catalog,
    IProviderDirectory directory,
    ICommissionRates commissions,
    IExtraWorkRepository extras,
    MoneySafety.PartsReceipt receipts,
    IAuditLog audit,
    BookingChatPoster chat,
    IUnitOfWork unitOfWork,
    IAlerts alerts,
    IClock clock)
{
    public const int MaxPageSize = 100;

    // ---------- Reading ----------

    public async Task<Result<BookingView>> GetAsync(Guid bookingId, CancellationToken cancellationToken)
    {
        var (failure, booking, viewer) = await LoadForParticipantAsync(bookingId, cancellationToken);
        return failure is not null ? Guard.Fail<BookingView>(failure) : Result.Ok(BookingView.For(booking!, viewer));
    }

    public async Task<Result<(IReadOnlyList<BookingView> Items, int Total)>> ListAsync(bool asProvider, BookingStatus? status, int page, int pageSize, CancellationToken cancellationToken, bool? active = null)
    {
        if (Guard.SignedIn(user, out var userId) is { } denied)
        {
            return Guard.Fail<(IReadOnlyList<BookingView>, int)>(denied);
        }

        if (page < 1 || pageSize is < 1 or > MaxPageSize)
        {
            return Result.Fail<(IReadOnlyList<BookingView>, int)>(ErrorKind.Validation, "list.paging", $"Use a page of 1 or more and a page size from 1 to {MaxPageSize}.");
        }

        var (items, total) = await bookings.ListAsync(new BookingListQuery(userId, asProvider, status, page, pageSize) { Active = active }, cancellationToken);
        return Result.Ok<(IReadOnlyList<BookingView>, int)>((items.Select(b => BookingView.For(b, userId)).ToList(), total));
    }

    public async Task<Result<QuotationView>> GetQuotationAsync(Guid bookingId, CancellationToken cancellationToken)
    {
        var (failure, booking, _) = await LoadForParticipantAsync(bookingId, cancellationToken);
        if (failure is not null)
        {
            return Guard.Fail<QuotationView>(failure);
        }

        var quotation = await quotations.FindByBookingAsync(bookingId, cancellationToken);
        return quotation is null ? Guard.NotFound<QuotationView>("quotation") : Result.Ok(QuotationView.From(quotation, booking!.ScheduledStart));
    }

    // ---------- Provider steps ----------

    public Task<Result<BookingView>> AcceptAsync(Guid bookingId, CancellationToken cancellationToken) =>
        AsProviderAsync(bookingId, "booking.accepted", BookingAlert.Accepted, async (booking, now) =>
        {
            if (booking.BookingType == BookingType.QuoteBased)
            {
                throw new DomainException("booking.price_first", "Send a price for this job. The customer pays in the app before you travel.");
            }

            if (booking.Slot is { } slot && slot.Start <= now)
            {
                throw new DomainException("booking.slot_past", "The requested time has passed. Decline and ask the customer to book again.");
            }

            // The database refuses two jobs at one time whatever happens; asking first gives an answer the provider can act on.
            if (booking is { Slot: { } time }
                && (await bookings.ListHoldingRangesAsync(booking.ProviderId, time.Start, time.End, cancellationToken)).Count > 0)
            {
                throw new DataConflictException("booking.time_held", "You already accepted another customer for this time. If they don't pay within 15 minutes, you can accept this one.");
            }

            var service = await catalog.FindServiceAsync(booking.ServiceId, cancellationToken)
                ?? throw new DomainException("service.not_found", "The service of this booking no longer exists.");
            var rate = await commissions.GetRateAsync(booking.ProviderId, service.CategoryId, now, cancellationToken);
            booking.Accept(now);

            // The database records every status step and allows no jump from requested to payment_pending,
            // so "accepted" is written first. Both writes stay in one transaction.
            await unitOfWork.CheckpointAsync(cancellationToken);
            booking.AgreeFixedPrice(service.BasePrice, rate, now);
        }, cancellationToken);

    public async Task<Result<BookingView>> DeclineAsync(Guid bookingId, string reason, CancellationToken cancellationToken)
    {
        var result = await AsProviderAsync(bookingId, "booking.declined", BookingAlert.Declined, async (booking, now) =>
        {
            booking.Decline(reason, now);
            if (booking.BookingType == BookingType.QuoteBased)
            {
                await chat.NoteAsync(booking, booking.ProviderId, $"Can't do this job: {booking.CancelReason}", null, now, cancellationToken);
            }
        }, cancellationToken);

        await chat.PublishAsync(cancellationToken);
        return result;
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
            if (booking.BookingType != BookingType.QuoteBased)
            {
                throw new DomainException("booking.not_quote_based", "This job has a fixed price.");
            }

            // Accepted and InspectionScheduled are left from the time a provider accepted first and could visit before quoting.
            if (booking.Status is not (BookingStatus.Requested or BookingStatus.Accepted or BookingStatus.InspectionScheduled or BookingStatus.Quoted))
            {
                throw new DomainException("quotation.wrong_status", "You can send a price only while the customer is waiting for one, and before they accept it.");
            }

            // A price is a promise for a time, so it can't be for a time that belongs to another customer.
            var jobTime = new TimeRange(command.ProposedStart, command.ProposedEnd);
            if ((await bookings.ListHoldingRangesAsync(booking.ProviderId, jobTime.Start, jobTime.End, cancellationToken)).Count > 0)
            {
                throw new DataConflictException("quotation.time_taken", "You already have a job at that time. Choose another time.");
            }

            if (booking.Status == BookingStatus.Requested)
            {
                // Sending a price is saying yes to the job. The database records every step, so "accepted" is written
                // first; both writes stay in one transaction.
                booking.Accept(now);
                await unitOfWork.CheckpointAsync(cancellationToken);
            }

            var quotation = await quotations.FindByBookingAsync(bookingId, cancellationToken);
            if (quotation is null)
            {
                quotation = new Quotation(bookingId, now);
                await quotations.AddAsync(quotation, cancellationToken);
            }

            var lines = command.Lines.Select(l => new QuotationLine(l.Kind, l.Description, l.Quantity, new Money(l.UnitPrice, booking.Currency))).ToList();
            // A price for a job at 9:00 means nothing after 9:00.
            var validUntil = command.ProposedStart < command.ValidUntil ? command.ProposedStart : command.ValidUntil;
            var version = quotation.AddVersion(lines, validUntil, command.Note, now, jobTime);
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
        // Another time is news of its own: the alert names it, or the customer sees only a price.
        var latest = result!.Latest!;
        var change = TimeChange.For(latest, result.Versions.FirstOrDefault(v => v.Id == latest.SupersedesId), quoted!.ScheduledStart);
        await alerts.BookingAsync(quoted, change is { SamePrice: true } ? BookingAlert.NewTime : BookingAlert.QuotationSent, cancellationToken, sentTotal, change is null ? null : latest.ProposedStart);
        return Result.Ok(QuotationView.From(result, quoted.ScheduledStart));
    }

    public Task<Result<BookingView>> StartAsync(Guid bookingId, CancellationToken cancellationToken) =>
        AsProviderAsync(bookingId, "booking.started", BookingAlert.Started, (booking, now) =>
        {
            booking.Start(now);
            return Task.CompletedTask;
        }, cancellationToken);

    /// <summary>"Yes, I'm coming", shortly before the job. The customer is told.</summary>
    public async Task<Result<BookingView>> ConfirmComingAsync(Guid bookingId, CancellationToken cancellationToken)
    {
        var (failure, booking, userId) = await LoadForParticipantAsync(bookingId, cancellationToken);
        if (failure is null && booking!.ProviderId == userId && booking is { Status: BookingStatus.Paid, ProviderConfirmedAt: not null })
        {
            return Result.Ok(BookingView.For(booking, userId)); // a second tap tells nobody again
        }

        return await AsProviderAsync(bookingId, "booking.coming", BookingAlert.ProviderComing, (coming, now) =>
        {
            coming.ConfirmComing(now);
            return Task.CompletedTask;
        }, cancellationToken);
    }

    /// <summary>"Yes, they came": the provider only forgot to start the job, so the customer does it for them.</summary>
    public async Task<Result<BookingView>> CameAsync(Guid bookingId, CancellationToken cancellationToken)
    {
        var (failure, booking, customerId) = await LoadForParticipantAsync(bookingId, cancellationToken);
        if (failure is not null)
        {
            return Guard.Fail<BookingView>(failure);
        }

        if (booking!.CustomerId != customerId)
        {
            return Result.Fail<BookingView>(ErrorKind.Forbidden, "booking.customer_only", "Only the customer can answer this.");
        }

        var now = clock.UtcNow;
        if (booking.Status == BookingStatus.InProgress)
        {
            return Result.Ok(BookingView.For(booking, customerId)); // the provider started it at the same moment
        }

        if (booking.NobodyCameFrom is not { } from || now < from)
        {
            return Result.Fail<BookingView>(ErrorKind.Conflict, "problem.not_open", "There is no question to answer on this booking any more.");
        }

        booking.Start(now);
        await audit.RecordAsync(customerId, "booking.started_by_customer", "booking", booking.Id, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await alerts.BookingAsync(booking, BookingAlert.StartedByCustomer, cancellationToken);
        return Result.Ok(BookingView.For(booking, customerId));
    }

    public Task<Result<BookingView>> MarkDoneAsync(Guid bookingId, CancellationToken cancellationToken) =>
        AsProviderAsync(bookingId, "booking.done", BookingAlert.Done, async (booking, now) =>
        {
            if (await extras.FindOpenAsync(bookingId, cancellationToken) is not null)
            {
                throw new DataConflictException("extra.waiting_answer", "The customer has not answered the extra work yet. Wait for the answer, or take the extra work back first.");
            }

            // "I finished this job", when they forgot to start it. The database records every step, so both are written.
            var forgotten = booking.Status == BookingStatus.Paid && now >= booking.ScheduledEnd;
            if ((forgotten || booking.Status == BookingStatus.InProgress) && await receipts.IsMissingAsync(booking, cancellationToken))
            {
                throw new DomainException("receipt.needed", "Add a photo of the receipt for the parts first. No receipt? Take a photo of the new parts.");
            }

            if (forgotten)
            {
                booking.Start(now);
                await unitOfWork.CheckpointAsync(cancellationToken);
            }

            booking.MarkDone(now);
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

        if (decision == QuotationDecision.Accept && booking.RequestGroupId is { } groupId)
        {
            // Several providers were asked: the customer takes one price at a time, even with two quick taps.
            await unitOfWork.CheckpointAsync(cancellationToken);
            await bookings.LockRequestsOfAsync(customerId, cancellationToken);
            var others = (await bookings.ListGroupAsync(groupId, cancellationToken)).Where(b => b.Id != booking.Id).ToList();
            if (others.FirstOrDefault(b => b.Status == BookingStatus.PaymentPending) is { } unpaid)
            {
                return Result.Fail<BookingView>(ErrorKind.Conflict, "booking.pay_first", $"Booking {unpaid.Code} is waiting for your payment. Pay it or cancel it first.");
            }

            if (others.Any(b => BookingStateMachine.IsPaidJob(b.Status)))
            {
                return Result.Fail<BookingView>(ErrorKind.Conflict, "booking.already_chosen", "You already paid another provider for this job.");
            }
        }

        var now = clock.UtcNow;
        var decided = quotation.Versions.FirstOrDefault(v => v.Id == versionId);
        string action;
        string note;
        BookingAlert alert;
        switch (decision)
        {
            case QuotationDecision.Accept:
                if (decided is { Status: QuotationStatus.Pending, ProposedSlot: { } job } && (await bookings.ListHoldingRangesAsync(booking.ProviderId, job.Start, job.End, cancellationToken)).Count > 0)
                {
                    // Paid jobs close the prices for their time, so here another customer has accepted and is paying.
                    throw new DataConflictException("booking.time_held", "Another customer is paying for this time right now. Try again in 15 minutes, or ask the provider for another time.");
                }

                var version = quotation.Accept(versionId, now);
                var service = await catalog.FindServiceAsync(booking.ServiceId, cancellationToken)
                    ?? throw new DomainException("service.not_found", "The service of this booking no longer exists.");
                var rate = await commissions.GetRateAsync(booking.ProviderId, service.CategoryId, now, cancellationToken);
                // Commission is taken on labour, inspection and extras; parts and materials pass through without commission.
                var commissionBase = version.Lines.Where(l => l.Kind != LineKind.Material).Aggregate(Money.Zero(version.Currency), (sum, l) => sum + l.Amount);
                booking.AgreePrice(version.Total, rate, version.Id, version.ProposedSlot, now, commissionBase);
                action = "quotation.accepted";
                alert = BookingAlert.QuotationAccepted;
                note = $"Accepted the price: {Conversation.Money(version.TotalAmount, version.Currency)}.";
                break;
            case QuotationDecision.RequestRevision:
                quotation.RequestRevision(versionId);
                action = "quotation.revision_requested";
                alert = BookingAlert.RevisionRequested;
                note = "Asked for a new price.";
                break;
            default:
                quotation.Reject(versionId);
                booking.RejectQuotation(now);
                action = "quotation.rejected";
                alert = BookingAlert.QuotationDeclined;
                note = decided is null ? "Said no to the price." : $"Said no to the price: {Conversation.Money(decided.TotalAmount, decided.Currency)}.";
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

        var now = clock.UtcNow;
        if (booking.IsAsked)
        {
            // "Yes, it's done", about a job nobody started or marked done. The database records every step, so each is written.
            (await extras.FindOpenAsync(bookingId, cancellationToken))?.Withdraw(now);
            while (booking.CatchUp(now))
            {
                await unitOfWork.CheckpointAsync(cancellationToken);
            }
        }

        booking.Confirm(now);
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

        // The provider of an instant booking hears of it only once it is paid, so an unpaid one ends without a word too.
        var unheard = booking!.CustomerId == userId && booking is { BookingType: BookingType.FixedPrice, Status: BookingStatus.PaymentPending }
            && await directory.BooksInstantlyAsync(booking.ProviderId, cancellationToken);
        booking.Cancel(reason, booking.ProviderId == userId, clock.UtcNow);
        await audit.RecordAsync(userId, "booking.cancelled", "booking", booking.Id, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        if (!unheard)
        {
            await alerts.BookingAsync(booking, booking.CustomerId == userId ? BookingAlert.CancelledByCustomer : BookingAlert.CancelledByProvider, cancellationToken);
        }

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
public sealed class ProcessTimeoutsHandler(IBookingRepository bookings, IUnitOfWork unitOfWork, IAlerts alerts, BookingChatPoster chat, IClock clock)
{
    public const int BatchSize = 200;

    public static readonly TimeSpan ReminderBefore = TimeSpan.FromMinutes(30);

    public async Task<int> HandleAsync(CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        var due = await bookings.ListDueForTimeoutAsync(now, ReminderBefore, BatchSize, cancellationToken);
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
        var closed = await TakenTimes.CloseAsync(bookings, unitOfWork, alerts, chat, now, cancellationToken);
        closed += await ChosenProviders.CloseOthersAsync(bookings, unitOfWork, alerts, chat, now, cancellationToken);
        return changed.Count + closed;
    }
}
