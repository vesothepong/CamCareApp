using CamCare.Application.Abstractions;
using CamCare.Application.Common;
using CamCare.Application.Features.Alerts;
using CamCare.Application.Features.Chat;
using CamCare.Application.Features.Marketplace;
using CamCare.Domain;
using CamCare.Domain.Bookings;
using CamCare.Domain.Catalog;
using CamCare.Domain.Common;
using CamCare.Domain.Scheduling;

namespace CamCare.Application.Features.Bookings;

public sealed record RequestBookingCommand(
    Guid ServiceId,
    Guid? AddressId,
    string AddressLine,
    string AddressDistrict,
    string? ProblemDescription,
    DateTimeOffset? PreferredStart,
    DateTimeOffset? PreferredEnd,
    decimal? Latitude = null,
    decimal? Longitude = null)
{
    /// <summary>The same price request to other providers too: their services, at most two. All of them get it, or none.</summary>
    public IReadOnlyList<Guid> AlsoServiceIds { get; init; } = [];
}

public sealed record BookingCreated(Guid Id, string Code, BookingStatus Status)
{
    /// <summary>Set when several providers were asked: the page where the customer compares their prices.</summary>
    public Guid? RequestGroupId { get; init; }
}

/// <summary>A customer asks a provider for a service (use case UC-04), or up to three providers for a price.</summary>
public sealed class RequestBookingHandler(
    ICurrentUser user,
    ICatalogRepository catalog,
    IProviderDirectory providers,
    IScheduleRepository schedule,
    IBookingRepository bookings,
    ICommissionRates commissions,
    BookingChatPoster chat,
    IUnitOfWork unitOfWork,
    IAlerts alerts,
    IClock clock)
{
    public async Task<Result<BookingCreated>> HandleAsync(RequestBookingCommand command, CancellationToken cancellationToken)
    {
        if (user.UserId is not { } customerId)
        {
            return Result.Fail<BookingCreated>(ErrorKind.Unauthorized, "auth.required", "Sign in to request a booking.");
        }

        var serviceIds = command.AlsoServiceIds.Prepend(command.ServiceId).ToList();
        if (serviceIds.Count > RequestLimits.MaxProviders)
        {
            return Result.Fail<BookingCreated>(ErrorKind.Validation, "booking.too_many_providers", $"You can ask up to {RequestLimits.MaxProviders} providers at once.");
        }

        var services = new List<ProviderService>();
        foreach (var serviceId in serviceIds)
        {
            var (failure, found) = await FindBookableAsync(serviceId, command, cancellationToken);
            if (failure is not null)
            {
                return Result.Fail<BookingCreated>(failure.Kind, failure.Code, failure.Message);
            }

            services.Add(found!);
        }

        var service = services[0];
        if (services.Count > 1
            && (services.Any(s => s.BookingType != BookingType.QuoteBased || s.CategoryId != service.CategoryId) || services.DistinctBy(s => s.ProviderId).Count() != services.Count))
        {
            return Result.Fail<BookingCreated>(ErrorKind.Validation, "booking.ask_several", "Only price requests for the same kind of work can go to several providers, once to each.");
        }

        if (command.PreferredStart.HasValue != command.PreferredEnd.HasValue)
        {
            return Result.Fail<BookingCreated>(ErrorKind.Validation, "booking.slot", "Give both a start and an end time, or neither.");
        }

        // Each provider plans their own length for the job, so for the others only the start is the same.
        TimeRange? SlotFor(ProviderService s) => command.PreferredStart is { } start && command.PreferredEnd is { } end
            ? new TimeRange(start, s == service ? end : start + s.SlotLength)
            : null;

        await unitOfWork.CheckpointAsync(cancellationToken);
        await bookings.LockRequestsOfAsync(customerId, cancellationToken);
        var open = await bookings.ListOpenOfCustomerAsync(customerId, cancellationToken);
        foreach (var asked in services)
        {
            if (RequestLimits.Check(open, asked.ProviderId, asked.Id, SlotFor(asked)) is { } refused)
            {
                return Result.Fail<BookingCreated>(ErrorKind.Conflict, refused.Code, refused.Message);
            }
        }

        // The provider set the price and the hours already, so there is nothing for them to answer: paying books the job.
        var instant = service.BookingType == BookingType.FixedPrice && await providers.BooksInstantlyAsync(service.ProviderId, cancellationToken);
        if (instant && open.FirstOrDefault(b => b.Status == BookingStatus.PaymentPending) is { } unpaid)
        {
            // An unpaid booking holds the time for 15 minutes; one at a time, so nobody can block a whole day for free.
            return Result.Fail<BookingCreated>(ErrorKind.Conflict, "booking.pay_first", $"Booking {unpaid.Code} is waiting for your payment. Pay it or cancel it first.");
        }

        var now = clock.UtcNow;
        foreach (var asked in services)
        {
            if (SlotFor(asked) is { } wanted && !await AvailabilityLookup.IsBookableAsync(asked, wanted, schedule, bookings, now, cancellationToken))
            {
                return asked == service
                    ? Result.Fail<BookingCreated>(ErrorKind.Conflict, "booking.slot_unavailable", "That time is not free. Choose one of the available times.")
                    : Result.Fail<BookingCreated>(ErrorKind.Conflict, "booking.provider_busy", "One of the providers you chose is not free at that time any more. Choose again.");
            }
        }

        var groupId = services.Count > 1 ? Guid.NewGuid() : (Guid?)null;
        var made = new List<Booking>();
        foreach (var asked in services)
        {
            var request = Booking.Request(
                customerId,
                asked.ProviderId,
                asked.Id,
                asked.BookingType,
                asked.Currency,
                command.AddressLine,
                command.AddressDistrict,
                command.AddressId,
                command.ProblemDescription,
                SlotFor(asked),
                now,
                MapPin.From(command.Latitude, command.Longitude),
                groupId);

            await bookings.AddAsync(request, cancellationToken);
            if (request.BookingType == BookingType.QuoteBased)
            {
                // The price is agreed in the chat, so the request itself is the first thing in it.
                await chat.RequestCardAsync(request, now, cancellationToken);
            }

            made.Add(request);
        }

        var booking = made[0];
        if (instant)
        {
            // The database records every step, so each status is written on its own; all of them stay in one transaction.
            // It also refuses a second hold on the same time, so of two customers at the same moment only one gets it.
            var rate = await commissions.GetRateAsync(booking.ProviderId, service.CategoryId, now, cancellationToken);
            await unitOfWork.CheckpointAsync(cancellationToken);
            booking.Accept(now);
            await unitOfWork.CheckpointAsync(cancellationToken);
            booking.AgreeFixedPrice(service.BasePrice, rate, now);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        await chat.PublishAsync(cancellationToken);
        if (!instant)
        {
            // An instant booking is news for the provider only once it is paid.
            foreach (var request in made)
            {
                await alerts.BookingAsync(request, BookingAlert.Requested, cancellationToken);
            }
        }

        return Result.Ok(new BookingCreated(booking.Id, booking.Code, booking.Status) { RequestGroupId = groupId });
    }

    /// <summary>The service, if it can be booked now and its provider travels to the address.</summary>
    private async Task<(Failure? Failure, ProviderService? Service)> FindBookableAsync(Guid serviceId, RequestBookingCommand command, CancellationToken cancellationToken)
    {
        static (Failure?, ProviderService?) Refuse(ErrorKind kind, string code, string message) => (new Failure(kind, code, message), null);

        var service = await catalog.FindServiceAsync(serviceId, cancellationToken);
        if (service is null)
        {
            return Refuse(ErrorKind.NotFound, "service.not_found", "That service does not exist.");
        }

        var category = await catalog.FindCategoryAsync(service.CategoryId, cancellationToken);
        if (!service.IsActive || category is not { IsActive: true })
        {
            return Refuse(ErrorKind.Validation, "service.inactive", "That service is not available.");
        }

        if (await providers.GetStatusAsync(service.ProviderId, cancellationToken) != ProviderStatus.Verified)
        {
            return Refuse(ErrorKind.Validation, "provider.not_verified", "That provider cannot take bookings yet.");
        }

        if (!await providers.IsListedAsync(service.ProviderId, cancellationToken))
        {
            return Refuse(ErrorKind.Validation, "provider.paused", "This provider is not taking new bookings right now. Please choose another provider.");
        }

        var pin = MapPin.From(command.Latitude, command.Longitude);
        var area = await schedule.FindWorkAreaAsync(service.ProviderId, cancellationToken);
        if (area is not null && pin is null)
        {
            return Refuse(ErrorKind.Validation, "booking.pin_required", "Set the place of the job on the map, so we can check that the provider travels there.");
        }

        var districts = (await schedule.ListAreasAsync(service.ProviderId, cancellationToken)).Select(a => a.District).ToList();
        return Coverage.Serves(area, districts, pin, command.AddressDistrict)
            ? (null, service)
            : Refuse(ErrorKind.Validation, "booking.outside_area", "This provider doesn't travel to that address. Choose a provider closer to it.");
    }
}
