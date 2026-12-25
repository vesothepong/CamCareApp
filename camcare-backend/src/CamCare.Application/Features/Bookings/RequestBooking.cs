using CamCare.Application.Abstractions;
using CamCare.Application.Common;
using CamCare.Application.Features.Alerts;
using CamCare.Application.Features.Marketplace;
using CamCare.Domain;
using CamCare.Domain.Bookings;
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
    decimal? Longitude = null);

public sealed record BookingCreated(Guid Id, string Code, BookingStatus Status);

/// <summary>A customer asks a provider for a service (use case UC-04).</summary>
public sealed class RequestBookingHandler(
    ICurrentUser user,
    ICatalogRepository catalog,
    IProviderDirectory providers,
    IScheduleRepository schedule,
    IBookingRepository bookings,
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

        var service = await catalog.FindServiceAsync(command.ServiceId, cancellationToken);
        if (service is null)
        {
            return Result.Fail<BookingCreated>(ErrorKind.NotFound, "service.not_found", "That service does not exist.");
        }

        var category = await catalog.FindCategoryAsync(service.CategoryId, cancellationToken);
        if (!service.IsActive || category is not { IsActive: true })
        {
            return Result.Fail<BookingCreated>(ErrorKind.Validation, "service.inactive", "That service is not available.");
        }

        var providerStatus = await providers.GetStatusAsync(service.ProviderId, cancellationToken);
        if (providerStatus != ProviderStatus.Verified)
        {
            return Result.Fail<BookingCreated>(ErrorKind.Validation, "provider.not_verified", "That provider cannot take bookings yet.");
        }

        if (command.PreferredStart.HasValue != command.PreferredEnd.HasValue)
        {
            return Result.Fail<BookingCreated>(ErrorKind.Validation, "booking.slot", "Give both a start and an end time, or neither.");
        }

        var pin = MapPin.From(command.Latitude, command.Longitude);
        var area = await schedule.FindWorkAreaAsync(service.ProviderId, cancellationToken);
        if (area is not null && pin is null)
        {
            return Result.Fail<BookingCreated>(ErrorKind.Validation, "booking.pin_required", "Set the place of the job on the map, so we can check that the provider travels there.");
        }

        var districts = (await schedule.ListAreasAsync(service.ProviderId, cancellationToken)).Select(a => a.District).ToList();
        if (!Coverage.Serves(area, districts, pin, command.AddressDistrict))
        {
            return Result.Fail<BookingCreated>(ErrorKind.Validation, "booking.outside_area", "This provider doesn't travel to that address. Choose a provider closer to it.");
        }

        TimeRange? slot = command.PreferredStart is { } start && command.PreferredEnd is { } end
            ? new TimeRange(start, end)
            : null;

        await unitOfWork.CheckpointAsync(cancellationToken);
        await bookings.LockRequestsOfAsync(customerId, cancellationToken);
        var open = await bookings.ListOpenOfCustomerAsync(customerId, cancellationToken);
        if (RequestLimits.Check(open, service.ProviderId, service.Id, slot) is { } refused)
        {
            return Result.Fail<BookingCreated>(ErrorKind.Conflict, refused.Code, refused.Message);
        }

        var now = clock.UtcNow;
        if (slot is { } wanted && !await AvailabilityLookup.IsBookableAsync(service, wanted, schedule, bookings, now, cancellationToken))
        {
            return Result.Fail<BookingCreated>(ErrorKind.Conflict, "booking.slot_unavailable", "That time is not free. Choose one of the available times.");
        }

        var booking = Booking.Request(
            customerId,
            service.ProviderId,
            service.Id,
            service.BookingType,
            service.Currency,
            command.AddressLine,
            command.AddressDistrict,
            command.AddressId,
            command.ProblemDescription,
            slot,
            now,
            pin);

        await bookings.AddAsync(booking, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await alerts.BookingAsync(booking, BookingAlert.Requested, cancellationToken);

        return Result.Ok(new BookingCreated(booking.Id, booking.Code, booking.Status));
    }
}
