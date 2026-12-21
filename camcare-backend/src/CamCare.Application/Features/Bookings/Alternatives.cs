using CamCare.Application.Abstractions;
using CamCare.Application.Common;
using CamCare.Application.Features.Marketplace;

namespace CamCare.Application.Features.Bookings;

public sealed record AlternativesView(Guid CategoryId, string District, IReadOnlyList<ProviderSearchItem> Providers);

/// <summary>
/// After a request ends without a job (no answer, declined, cancelled by the provider), the customer sees other
/// providers of the same kind of service: first in the same district, else anywhere, best rated first.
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

        var nearby = await SearchAsync(service.CategoryId, booking.AddressDistrict, booking.ProviderId, cancellationToken);
        var providers = nearby.Count > 0 ? nearby : await SearchAsync(service.CategoryId, null, booking.ProviderId, cancellationToken);
        return Result.Ok(new AlternativesView(service.CategoryId, booking.AddressDistrict, providers));
    }

    private async Task<IReadOnlyList<ProviderSearchItem>> SearchAsync(Guid categoryId, string? district, Guid excluded, CancellationToken cancellationToken)
    {
        var page = await search.SearchAsync(new ProviderSearchQuery(categoryId, district, null, null, ProviderSort.Rating, 1, MaxProviders + 1), cancellationToken);
        return page.Items.Where(p => p.ProviderId != excluded).Take(MaxProviders).ToList();
    }
}
