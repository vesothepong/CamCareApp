using CamCare.Application.Abstractions;
using CamCare.Application.Common;
using CamCare.Application.Features.Marketplace;
using CamCare.Application.Features.Chat;
using CamCare.Domain;
using CamCare.Domain.Bookings;
using CamCare.Domain.Common;
using CamCare.Domain.Quotations;

namespace CamCare.Application.Features.Bookings;

public sealed record QuotationLineInput(LineKind Kind, string Description, decimal Quantity, decimal UnitPrice);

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
        AsProviderAsync(bookingId, "booking.accepted", async (booking, now) =>
        {
            if (booking.Slot is { } slot && slot.Start <= now)
            {
                throw new DomainException("booking.slot_past", "The requested time has passed. Decline and ask the customer to book again.");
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
        AsProviderAsync(bookingId, "booking.declined", (booking, now) =>
        {
            booking.Decline(reason, now);
            return Task.CompletedTask;
        }, cancellationToken);

    public Task<Result<BookingView>> ScheduleInspectionAsync(Guid bookingId, DateTimeOffset start, DateTimeOffset end, CancellationToken cancellationToken) =>
        AsProviderAsync(bookingId, "booking.inspection_scheduled", (booking, now) =>
        {
            booking.ScheduleInspection(new TimeRange(start, end), now);
            return Task.CompletedTask;
        }, cancellationToken);

    public async Task<Result<QuotationView>> SendQuotationAsync(Guid bookingId, SendQuotationCommand command, CancellationToken cancellationToken)
    {
        Quotation? result = null;
        var outcome = await AsProviderAsync(bookingId, "quotation.sent", async (booking, now) =>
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
        }, cancellationToken);

        if (!outcome.IsSuccess)
        {
            return Guard.Fail<QuotationView>(outcome.Failure!);
        }

        await chat.PublishAsync(cancellationToken);
        return Result.Ok(QuotationView.From(result!));
    }

    public Task<Result<BookingView>> StartAsync(Guid bookingId, CancellationToken cancellationToken) =>
        AsProviderAsync(bookingId, "booking.started", (booking, now) =>
        {
            booking.Start(now);
            return Task.CompletedTask;
        }, cancellationToken);

    public Task<Result<BookingView>> MarkDoneAsync(Guid bookingId, CancellationToken cancellationToken) =>
        AsProviderAsync(bookingId, "booking.done", (booking, now) =>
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
                note = $"Accepted the quotation (version {version.VersionNo}).";
                break;
            case QuotationDecision.RequestRevision:
                quotation.RequestRevision(versionId);
                action = "quotation.revision_requested";
                note = $"Asked for a new price (version {decided?.VersionNo}).";
                break;
            default:
                quotation.Reject(versionId);
                booking.RejectQuotation(now);
                action = "quotation.rejected";
                note = $"Declined the quotation (version {decided?.VersionNo}).";
                break;
        }

        await chat.NoteAsync(booking, customerId, note, versionId, now, cancellationToken);
        await audit.RecordAsync(customerId, action, "booking", booking.Id, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await chat.PublishAsync(cancellationToken);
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

        booking!.Cancel(reason, clock.UtcNow);
        await audit.RecordAsync(userId, "booking.cancelled", "booking", booking.Id, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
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

    private async Task<Result<BookingView>> AsProviderAsync(Guid bookingId, string action, Func<Booking, DateTimeOffset, Task> step, CancellationToken cancellationToken)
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
        return Result.Ok(BookingView.For(booking, userId));
    }
}

/// <summary>Run every minute by a background job: applies the time limits that free slots and close stale bookings.</summary>
public sealed class ProcessTimeoutsHandler(IBookingRepository bookings, IUnitOfWork unitOfWork, IClock clock)
{
    public const int BatchSize = 200;

    public async Task<int> HandleAsync(CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        var due = await bookings.ListDueForTimeoutAsync(now, BatchSize, cancellationToken);
        var changed = due.Count(booking => booking.ApplyTimeout(now));
        if (changed > 0)
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return changed;
    }
}
