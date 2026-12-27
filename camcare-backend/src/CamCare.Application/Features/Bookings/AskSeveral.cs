using CamCare.Application.Abstractions;
using CamCare.Application.Common;
using CamCare.Application.Features.Alerts;
using CamCare.Application.Features.Chat;
using CamCare.Application.Features.Marketplace;
using CamCare.Application.Features.Trust;
using CamCare.Domain;
using CamCare.Domain.Bookings;
using CamCare.Domain.Catalog;
using CamCare.Domain.Common;
using CamCare.Domain.Providers;
using CamCare.Domain.Scheduling;

namespace CamCare.Application.Features.Bookings;

/// <summary>A provider the customer can ask for a price, and the service the request would be for.</summary>
public sealed record ProviderToAsk(Guid ServiceId, Guid ProviderId, string BusinessName, string? PhotoUrl, decimal RatingAvg, int RatingCount, int? DistanceKm);

/// <summary>The provider the customer came from, and others who can do the same job at the same place and time.</summary>
public sealed record ProvidersToAskView(ProviderToAsk Chosen, IReadOnlyList<ProviderToAsk> Others);

/// <summary>One provider's answer to a price request. <c>Price</c> is set while there is a price the customer can accept or has accepted.</summary>
public sealed record OfferView(
    BookingView Booking,
    string? PhotoUrl,
    decimal RatingAvg,
    int RatingCount,
    int? DistanceKm,
    decimal? Price,
    DateTimeOffset? PriceStart,
    DateTimeOffset? PriceEnd,
    DateTimeOffset? ValidUntil);

/// <summary>A price request that went to several providers, with what each of them answered.</summary>
public sealed record PriceRequestView(Guid Id, string? Problem, string AddressDistrict, DateTimeOffset? ScheduledStart, IReadOnlyList<OfferView> Offers);

/// <summary>
/// "Ask up to 3 providers": before sending, who else can do the job; afterwards, the answers side by side. The request
/// itself is made by <see cref="RequestBookingHandler"/>, one booking per provider.
/// </summary>
public sealed class AskSeveralHandler(
    ICurrentUser user,
    ICatalogRepository catalog,
    IProviderApplicationRepository providers,
    IProviderSearch search,
    IScheduleRepository schedule,
    IBookingRepository bookings,
    IQuotationRepository quotations,
    ProviderPhotoLinks photos,
    BookingLabeler labeler,
    IClock clock)
{
    public const int MaxOthers = 8;

    /// <summary>How many of the closest providers are looked at. Each one costs a look at their calendar.</summary>
    public const int MaxLookedAt = 20;

    public async Task<Result<ProvidersToAskView>> ListAsync(Guid serviceId, DateTimeOffset? start, MapPin? place, string? district, CancellationToken cancellationToken)
    {
        if (Guard.SignedIn(user, out var customerId) is { } denied)
        {
            return Guard.Fail<ProvidersToAskView>(denied);
        }

        var service = await catalog.FindServiceAsync(serviceId, cancellationToken);
        if (service is null || !service.IsActive || await providers.FindAsync(service.ProviderId, cancellationToken) is not { Status: ProviderStatus.Verified } chosen)
        {
            return Guard.NotFound<ProvidersToAskView>("service");
        }

        if (service.BookingType != BookingType.QuoteBased)
        {
            return Result.Fail<ProvidersToAskView>(ErrorKind.Validation, "booking.not_quote_based", "This service has a fixed price.");
        }

        var now = clock.UtcNow;
        var open = await bookings.ListOpenOfCustomerAsync(customerId, cancellationToken);
        var sort = place is null ? ProviderSort.Rating : ProviderSort.Distance;
        var near = await search.SearchAsync(new ProviderSearchQuery(service.CategoryId, district, null, null, sort, 1, MaxLookedAt) { Near = place }, cancellationToken);
        var others = new List<(ProviderSearchItem Provider, ProviderService Service)>();
        foreach (var item in near.Items.Where(p => p.ProviderId != service.ProviderId && p.ProviderId != customerId))
        {
            if (others.Count == MaxOthers)
            {
                break;
            }

            var offered = (await catalog.ListServicesAsync(item.ProviderId, activeOnly: true, cancellationToken))
                .Where(s => s.CategoryId == service.CategoryId && s.BookingType == BookingType.QuoteBased)
                .OrderByDescending(s => string.Equals(s.TitleEn, service.TitleEn, StringComparison.OrdinalIgnoreCase))
                .FirstOrDefault();
            if (offered is null)
            {
                continue;
            }

            TimeRange? slot = start is { } from ? new TimeRange(from, from + offered.SlotLength) : null;
            if (RequestLimits.AlreadyAsked(open, item.ProviderId, offered.Id, slot) is not null
                || (slot is { } wanted && !await AvailabilityLookup.IsBookableAsync(offered, wanted, schedule, bookings, now, cancellationToken)))
            {
                continue;
            }

            others.Add((item, offered));
        }

        var urls = await photos.ProfileUrlsAsync(others.Select(o => o.Provider.ProviderId).Append(service.ProviderId).ToList(), cancellationToken);
        var area = await schedule.FindWorkAreaAsync(service.ProviderId, cancellationToken);
        int? away = area is not null && place is { } pin ? Coverage.RoundedKm(area.Base.DistanceKmTo(pin)) : null;
        return Result.Ok(new ProvidersToAskView(
            new ProviderToAsk(service.Id, chosen.Id, chosen.BusinessName, urls.GetValueOrDefault(chosen.Id), chosen.RatingAvg, chosen.RatingCount, away),
            others.Select(o => new ProviderToAsk(o.Service.Id, o.Provider.ProviderId, o.Provider.BusinessName, urls.GetValueOrDefault(o.Provider.ProviderId),
                o.Provider.RatingAvg, o.Provider.RatingCount, o.Provider.DistanceKm)).ToList()));
    }

    /// <summary>The answers so far, for the customer only: a provider never sees who else was asked, or their prices.</summary>
    public async Task<Result<PriceRequestView>> GetAsync(Guid groupId, string? language, CancellationToken cancellationToken)
    {
        if (Guard.SignedIn(user, out var customerId) is { } denied)
        {
            return Guard.Fail<PriceRequestView>(denied);
        }

        var group = await bookings.ListGroupAsync(groupId, cancellationToken);
        if (group.Count == 0 || group[0].CustomerId != customerId)
        {
            return Result.Fail<PriceRequestView>(ErrorKind.NotFound, "price_request.not_found", "That price request does not exist.");
        }

        var urls = await photos.ProfileUrlsAsync(group.Select(b => b.ProviderId).ToList(), cancellationToken);
        var views = await labeler.ApplyAsync(group.Select(b => BookingView.For(b, customerId)).ToList(), language, cancellationToken);
        var now = clock.UtcNow;
        var offers = new List<OfferView>();
        foreach (var (booking, view) in group.Zip(views))
        {
            var provider = await providers.FindAsync(booking.ProviderId, cancellationToken);
            var latest = (await quotations.FindByBookingAsync(booking.Id, cancellationToken))?.Latest;
            var usable = latest is { Status: QuotationStatus.Accepted } || (latest is { Status: QuotationStatus.Pending } && latest.ValidUntil > now) ? latest : null;
            offers.Add(new OfferView(
                view,
                urls.GetValueOrDefault(booking.ProviderId),
                provider?.RatingAvg ?? 0m,
                provider?.RatingCount ?? 0,
                JobDistance.Km(await schedule.FindWorkAreaAsync(booking.ProviderId, cancellationToken), booking),
                usable?.TotalAmount,
                usable?.ProposedStart,
                usable?.ProposedEnd,
                usable?.ValidUntil));
        }

        return Result.Ok(new PriceRequestView(groupId, group[0].ProblemDescription, group[0].AddressDistrict, group[0].ScheduledStart, offers.OrderBy(Rank).ThenBy(o => o.Price ?? decimal.MaxValue).ToList()));
    }

    // The one that was paid first, then prices from low to high, then those who still have to answer, then the closed ones.
    private static int Rank(OfferView o) => o.Booking.Status switch
    {
        BookingStatus.PaymentPending => 1,
        BookingStatus.Quoted when o.Price is not null => 2,
        BookingStatus.Requested or BookingStatus.Accepted or BookingStatus.InspectionScheduled or BookingStatus.Quoted => 3,
        BookingStatus.Cancelled or BookingStatus.Declined or BookingStatus.Rejected or BookingStatus.Expired => 4,
        _ => 0,
    };
}

/// <summary>
/// When the customer pays one of the providers they asked, the requests to the others close by themselves and those
/// providers are told: nobody has to write "sorry, I took someone else".
/// </summary>
public static class ChosenProviders
{
    public const string Reason = "The customer chose another provider.";

    public const int BatchSize = 200;

    public static bool ClosedBy(Booking booking) => booking.Status == BookingStatus.Cancelled && booking.RequestGroupId is not null && booking.CancelReason == Reason;

    public static async Task<int> CloseOthersAsync(IBookingRepository bookings, IUnitOfWork unitOfWork, IAlerts alerts, BookingChatPoster chat, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var others = await bookings.ListOpenBesideChosenAsync(BatchSize, cancellationToken);
        if (others.Count == 0)
        {
            return 0;
        }

        foreach (var other in others)
        {
            other.Cancel(Reason, byProvider: false, now);
            await chat.NoteAsync(other, other.CustomerId, Reason, null, now, cancellationToken);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        await chat.PublishAsync(cancellationToken);
        foreach (var other in others)
        {
            await alerts.BookingAsync(other, BookingAlert.ChoseAnother, cancellationToken);
        }

        return others.Count;
    }
}
