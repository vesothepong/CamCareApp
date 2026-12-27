using CamCare.Application.Abstractions;
using CamCare.Application.Common;
using CamCare.Application.Features.Marketplace;
using CamCare.Domain.Bookings;

namespace CamCare.Application.Features.Bookings;

public sealed record AlternativesView(Guid CategoryId, string District, IReadOnlyList<ProviderSearchItem> Providers);

/// <summary>
/// After a request ends without a job (no answer, declined, cancelled by the provider), the customer sees other
/// providers of the same kind of service: those who travel to the address, closest first, else anyone.
/// </summary>
public sealed class BookingAlternativesHandler(ICurrentUser user, IBookingRepository bookings, ICatalogRepository catalog, IProviderSearch search)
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
        var nearby = await SearchAsync(service.CategoryId, booking, asked, anywhere: false, cancellationToken);
        var providers = nearby.Count > 0 ? nearby : await SearchAsync(service.CategoryId, booking, asked, anywhere: true, cancellationToken);
        return Result.Ok(new AlternativesView(service.CategoryId, booking.AddressDistrict, providers));
    }

    private async Task<IReadOnlyList<ProviderSearchItem>> SearchAsync(Guid categoryId, Booking booking, List<Guid> asked, bool anywhere, CancellationToken cancellationToken)
    {
        var near = MapPin.From(booking.Latitude, booking.Longitude);
        var sort = near is null ? ProviderSort.Rating : ProviderSort.Distance;
        var query = new ProviderSearchQuery(categoryId, booking.AddressDistrict, null, null, sort, 1, MaxProviders + asked.Count) { Near = near, Anywhere = anywhere };
        var page = await search.SearchAsync(query, cancellationToken);
        return page.Items.Where(p => !asked.Contains(p.ProviderId)).Take(MaxProviders).ToList();
    }
}
