using CamCare.Application.Abstractions;
using CamCare.Application.Features.Marketplace;
using CamCare.Domain;
using CamCare.Domain.Common;

namespace CamCare.Application.Features.Bookings;

/// <summary>
/// What a booking is (the service), who it is with, and where its quotation stands (quote-based bookings only), for
/// lists and detail pages. The quotation status tells a provider when a customer asked for a new price: the booking
/// itself stays "quoted" then, so without it the list could not show that the next step is the provider's.
/// </summary>
public sealed record BookingLabel(string ServiceTitle, string OtherPartyName, QuotationStatus? QuotationStatus = null)
{
    /// <summary>For the provider of a waiting fixed-price request: how many other customers wait for the same time.</summary>
    public int OthersWaiting { get; init; }

    /// <summary>A waiting fixed-price request whose time is held for another customer, who was accepted and is paying.</summary>
    public bool TimeHeld { get; init; }

    /// <summary>How many providers got the same price request; 1 for any other booking.</summary>
    public int AskedProviders { get; init; } = 1;
}

public interface IBookingLabelSource
{
    /// <summary>Labels for bookings as one viewer sees them. Bookings the viewer is not part of are left out.</summary>
    Task<IReadOnlyDictionary<Guid, BookingLabel>> GetAsync(IReadOnlyCollection<Guid> bookingIds, Guid viewerId, string language, CancellationToken cancellationToken);
}

/// <summary>
/// Adds the service title and the other person's name to booking views, so apps can show more than a code. For a provider's
/// waiting fixed-price request it also adds what the job pays, so they know it before they accept.
/// </summary>
public sealed class BookingLabeler(IBookingLabelSource source, ICatalogRepository catalog, ICommissionRates commissions, IClock clock, ICurrentUser user)
{
    public async Task<IReadOnlyList<BookingView>> ApplyAsync(IReadOnlyList<BookingView> views, string? language, CancellationToken cancellationToken)
    {
        if (user.UserId is not { } viewerId || views.Count == 0)
        {
            return views;
        }

        var labels = await source.GetAsync(views.Select(v => v.Id).ToList(), viewerId, language == "km" ? "km" : "en", cancellationToken);
        var labelled = views.Select(v => labels.TryGetValue(v.Id, out var l) ? v with { ServiceTitle = l.ServiceTitle, OtherPartyName = l.OtherPartyName, QuotationStatus = l.QuotationStatus, OthersWaiting = l.OthersWaiting, TimeHeld = l.TimeHeld, AskedProviders = l.AskedProviders } : v).ToList();
        return await AddListedPricesAsync(labelled, viewerId, cancellationToken);
    }

    /// <summary>
    /// The listed price and today's commission: the same numbers accepting would agree on (see BookingLifecycleHandler.AcceptAsync).
    /// The booking itself gets its amounts only then.
    /// </summary>
    private async Task<IReadOnlyList<BookingView>> AddListedPricesAsync(List<BookingView> views, Guid viewerId, CancellationToken cancellationToken)
    {
        var known = new Dictionary<Guid, (Money Price, Money Commission)?>();
        for (var i = 0; i < views.Count; i++)
        {
            var view = views[i];
            if (view is not { Status: BookingStatus.Requested, BookingType: BookingType.FixedPrice, Total: null } || view.ProviderId != viewerId)
            {
                continue;
            }

            if (!known.TryGetValue(view.ServiceId, out var amounts))
            {
                if (await catalog.FindServiceAsync(view.ServiceId, cancellationToken) is { BasePrice: { } listed and > 0 } service)
                {
                    var price = new Money(listed, view.Currency);
                    amounts = (price, price.Percent(await commissions.GetRateAsync(viewerId, service.CategoryId, clock.UtcNow, cancellationToken)));
                }

                known[view.ServiceId] = amounts;
            }

            if (amounts is { } a)
            {
                views[i] = view with { Total = a.Price.Amount, CommissionAmount = a.Commission.Amount, ProviderEarnings = a.Price.Amount - a.Commission.Amount };
            }
        }

        return views;
    }
}
