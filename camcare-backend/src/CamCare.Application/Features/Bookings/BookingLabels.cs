using CamCare.Application.Abstractions;
using CamCare.Application.Features.Marketplace;

namespace CamCare.Application.Features.Bookings;

/// <summary>What a booking is (the service) and who it is with, for lists and detail pages.</summary>
public sealed record BookingLabel(string ServiceTitle, string OtherPartyName);

public interface IBookingLabelSource
{
    /// <summary>Labels for bookings as one viewer sees them. Bookings the viewer is not part of are left out.</summary>
    Task<IReadOnlyDictionary<Guid, BookingLabel>> GetAsync(IReadOnlyCollection<Guid> bookingIds, Guid viewerId, string language, CancellationToken cancellationToken);
}

/// <summary>Adds the service title and the other person's name to booking views, so apps can show more than a code.</summary>
public sealed class BookingLabeler(IBookingLabelSource source, ICurrentUser user)
{
    public async Task<IReadOnlyList<BookingView>> ApplyAsync(IReadOnlyList<BookingView> views, string? language, CancellationToken cancellationToken)
    {
        if (user.UserId is not { } viewerId || views.Count == 0)
        {
            return views;
        }

        var labels = await source.GetAsync(views.Select(v => v.Id).ToList(), viewerId, language == "km" ? "km" : "en", cancellationToken);
        return views.Select(v => labels.TryGetValue(v.Id, out var l) ? v with { ServiceTitle = l.ServiceTitle, OtherPartyName = l.OtherPartyName } : v).ToList();
    }
}
