using CamCare.Application.Abstractions;
using CamCare.Application.Common;
using CamCare.Application.Features.Marketplace;
using CamCare.Domain;
using CamCare.Domain.Bookings;
using CamCare.Domain.Scheduling;

namespace CamCare.Application.Features.Bookings;

public sealed record AlternativesView(Guid CategoryId, string District, IReadOnlyList<ProviderSearchItem> Providers)
{
    /// <summary>The job was for today and fell through: these providers all have a free time today.</summary>
    public bool FreeToday { get; init; }
}

/// <summary>
/// After a request ends without a job (no answer, declined, cancelled by the provider), the customer sees other
/// providers of the same kind of service: those who travel to the address, closest first, else anyone.
/// </summary>
public sealed class BookingAlternativesHandler(ICurrentUser user, IBookingRepository bookings, ICatalogRepository catalog, IProviderSearch search, IScheduleRepository schedule, IClock clock)
{
    public const int MaxProviders = 3;

    public async Task<Result<AlternativesView>> GetAsync(Guid bookingId, CancellationToken cancellationToken)
    {
        if (Guard.SignedIn(user, out var userId) is { } denied)
        {
            return Guard.Fail<AlternativesView>(denied);
        }

        var booking = await bookings.FindAsync(bookingId, cancellationToken);
        if (booking is null || booking.CustomerId != userId)
        {
            return Result.Fail<AlternativesView>(ErrorKind.NotFound, "booking.not_found", "That booking does not exist.");
        }

        var service = await catalog.FindServiceAsync(booking.ServiceId, cancellationToken);
        if (service is null)
        {
            return Result.Ok(new AlternativesView(Guid.Empty, booking.AddressDistrict, []));
        }

        // Providers who already got the same price request are not a new choice.
        var asked = booking.RequestGroupId is { } groupId
            ? (await bookings.ListGroupAsync(groupId, cancellationToken)).Select(b => b.ProviderId).ToList()
            : [booking.ProviderId];
        if (await FreeTodayAsync(service.CategoryId, booking, asked, cancellationToken) is { Count: > 0 } today)
        {
            return Result.Ok(new AlternativesView(service.CategoryId, booking.AddressDistrict, today) { FreeToday = true });
        }

        var nearby = await SearchAsync(service.CategoryId, booking, asked, MaxProviders, anywhere: false, cancellationToken);
        var providers = nearby.Count > 0 ? nearby : await SearchAsync(service.CategoryId, booking, asked, MaxProviders, anywhere: true, cancellationToken);
        return Result.Ok(new AlternativesView(service.CategoryId, booking.AddressDistrict, providers));
    }

    /// <summary>A paid job for today that fell through: the customer still needs someone today, so only providers with a free time are of use.</summary>
    private async Task<IReadOnlyList<ProviderSearchItem>> FreeTodayAsync(Guid categoryId, Booking booking, List<Guid> asked, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        var today = DateOnly.FromDateTime(CambodiaTime.ToLocal(now).DateTime);
        var found = new List<ProviderSearchItem>();
        if (booking.Status is not (BookingStatus.Paid or BookingStatus.Disputed or BookingStatus.Cancelled)
            || booking.ScheduledStart is not { } start || DateOnly.FromDateTime(CambodiaTime.ToLocal(start).DateTime) != today)
        {
            return found;
        }

        foreach (var provider in await SearchAsync(categoryId, booking, asked, AskSeveralHandler.MaxLookedAt, anywhere: false, cancellationToken))
        {
            foreach (var offered in (await catalog.ListServicesAsync(provider.ProviderId, activeOnly: true, cancellationToken)).Where(s => s.CategoryId == categoryId))
            {
                if ((await AvailabilityLookup.FreeSlotsAsync(offered, today, schedule, bookings, now, cancellationToken)).Count > 0)
                {
                    found.Add(provider);
                    break;
                }
            }

            if (found.Count == MaxProviders)
            {
                break;
            }
        }

        return found;
    }

    private async Task<IReadOnlyList<ProviderSearchItem>> SearchAsync(Guid categoryId, Booking booking, List<Guid> asked, int take, bool anywhere, CancellationToken cancellationToken)
    {
        var near = MapPin.From(booking.Latitude, booking.Longitude);
        var sort = near is null ? ProviderSort.Rating : ProviderSort.Distance;
        var query = new ProviderSearchQuery(categoryId, booking.AddressDistrict, null, null, sort, 1, take + asked.Count) { Near = near, Anywhere = anywhere };
        var page = await search.SearchAsync(query, cancellationToken);
        return page.Items.Where(p => !asked.Contains(p.ProviderId)).Take(take).ToList();
    }
}
