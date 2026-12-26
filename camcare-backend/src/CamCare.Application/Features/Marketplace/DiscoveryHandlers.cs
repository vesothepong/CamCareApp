using CamCare.Application.Abstractions;
using CamCare.Application.Common;
using CamCare.Application.Features.Reviews;
using CamCare.Application.Features.Trust;
using CamCare.Domain;
using CamCare.Domain.Bookings;
using CamCare.Domain.Catalog;
using CamCare.Domain.Common;
using CamCare.Domain.Scheduling;

namespace CamCare.Application.Features.Marketplace;

public sealed record ProviderProfileView(
    Guid ProviderId,
    string BusinessName,
    ProviderType Type,
    string? Bio,
    decimal RatingAvg,
    int RatingCount,
    int? AvgResponseMinutes,
    DateTimeOffset? VerifiedSince,
    IReadOnlyList<string> Districts,
    IReadOnlyList<ServiceView> Services,
    int CompletedJobs,
    IReadOnlyList<ReviewView> RecentReviews,
    string? PhotoUrl,
    IReadOnlyList<PhotoView> WorkPhotos,
    IReadOnlyList<string> CheckedDocuments)
{
    /// <summary>How far the provider travels from their base; null while they still use districts.</summary>
    public int? RadiusKm { get; init; }
}

/// <summary>Whether a provider travels to a place, and about how far away they are.</summary>
public sealed record ReachView(bool Serves, int? DistanceKm, int? RadiusKm);

/// <summary>Search, provider profiles and free times. All public: customers browse before they sign in (UC-02, UC-03).</summary>
public sealed class DiscoveryHandler(
    IProviderSearch search,
    IProviderApplicationRepository providers,
    ICatalogRepository catalog,
    IScheduleRepository schedule,
    IBookingRepository bookings,
    IReviewStore reviews,
    ProviderPhotoLinks photos,
    IClock clock)
{
    public const int MaxPageSize = 50;

    /// <summary>How many of the newest reviews a provider page shows before "See all".</summary>
    public const int RecentReviewCount = 3;

    public async Task<Result<ProviderSearchPage>> SearchAsync(ProviderSearchQuery query, CancellationToken cancellationToken)
    {
        if (query.Page < 1 || query.PageSize is < 1 or > MaxPageSize)
        {
            return Result.Fail<ProviderSearchPage>(ErrorKind.Validation, "search.paging", $"Use a page of 1 or more and a page size from 1 to {MaxPageSize}.");
        }

        if (query.MinRating is < 0 or > 5 || query.MaxPrice is < 0 || query.District is { Length: > 60 })
        {
            return Result.Fail<ProviderSearchPage>(ErrorKind.Validation, "search.filters", "Check the filters: rating 0 to 5, price 0 or more, district up to 60 characters.");
        }

        var page = await search.SearchAsync(query with { District = string.IsNullOrWhiteSpace(query.District) ? null : query.District.Trim() }, cancellationToken);
        var urls = await photos.ProfileUrlsAsync(page.Items.Select(i => i.ProviderId).ToList(), cancellationToken);
        return Result.Ok(page with { Items = page.Items.Select(i => i with { PhotoUrl = urls.GetValueOrDefault(i.ProviderId) }).ToList() });
    }

    public async Task<Result<ProviderProfileView>> GetProfileAsync(Guid providerId, string language, CancellationToken cancellationToken)
    {
        var provider = await providers.FindAsync(providerId, cancellationToken);
        if (provider is null || provider.Status != ProviderStatus.Verified)
        {
            return Guard.NotFound<ProviderProfileView>("provider");
        }

        var services = await PublicServicesAsync(providerId, cancellationToken);
        var areas = await schedule.ListAreasAsync(providerId, cancellationToken);
        var completedJobs = await reviews.CountCompletedJobsAsync(providerId, cancellationToken);
        var (recent, _) = await reviews.ListForProviderAsync(providerId, 0, RecentReviewCount, cancellationToken);
        var (profilePhoto, workPhotos) = await photos.ForProviderAsync(providerId, cancellationToken);

        // What CamCare checked before approving, so the badge says more than "verified": an ID, a certificate or a reference.
        var checkedDocuments = provider.Documents.Where(d => d.Status == DocStatus.Approved).Select(d => d.DocType)
            .Distinct(StringComparer.Ordinal).OrderBy(d => d, StringComparer.Ordinal).ToList();
        return Result.Ok(new ProviderProfileView(
            provider.Id,
            provider.BusinessName,
            provider.Type,
            provider.Bio,
            provider.RatingAvg,
            provider.RatingCount,
            provider.AvgResponseMinutes,
            provider.VerifiedAt,
            areas.Select(a => a.District).OrderBy(d => d, StringComparer.Ordinal).ToList(),
            services.Select(s => ServiceView.From(s, language) with { InstantBooking = provider.InstantBooking && s.BookingType == BookingType.FixedPrice }).ToList(),
            completedJobs,
            recent.Select(r => ReviewHandler.ToView(r, language)).ToList(),
            profilePhoto?.Url,
            workPhotos,
            checkedDocuments)
        {
            RadiusKm = (await schedule.FindWorkAreaAsync(providerId, cancellationToken))?.RadiusKm,
        });
    }

    /// <summary>Asked while the customer moves the pin, so they know before they book.</summary>
    public async Task<Result<ReachView>> GetReachAsync(Guid providerId, MapPin place, string? district, CancellationToken cancellationToken)
    {
        var provider = await providers.FindAsync(providerId, cancellationToken);
        if (provider is null || provider.Status != ProviderStatus.Verified)
        {
            return Guard.NotFound<ReachView>("provider");
        }

        var area = await schedule.FindWorkAreaAsync(providerId, cancellationToken);
        var districts = (await schedule.ListAreasAsync(providerId, cancellationToken)).Select(a => a.District).ToList();
        return Result.Ok(new ReachView(
            Coverage.Serves(area, districts, place, district),
            area is null ? null : Coverage.RoundedKm(area.Base.DistanceKmTo(place)),
            area?.RadiusKm));
    }

    public async Task<Result<IReadOnlyList<SlotView>>> GetAvailabilityAsync(Guid serviceId, DateOnly localDate, CancellationToken cancellationToken)
    {
        var service = await catalog.FindServiceAsync(serviceId, cancellationToken);
        if (service is null || !service.IsActive)
        {
            return Guard.NotFound<IReadOnlyList<SlotView>>("service");
        }

        var provider = await providers.FindAsync(service.ProviderId, cancellationToken);
        if (provider is null || provider.Status != ProviderStatus.Verified)
        {
            return Guard.NotFound<IReadOnlyList<SlotView>>("service");
        }

        var slots = await FreeSlotsAsync(service, localDate, cancellationToken);
        return Result.Ok<IReadOnlyList<SlotView>>(slots.Select(s => new SlotView(s.Start, s.End)).ToList());
    }

    /// <summary>Every time in the provider's hours on one day, each marked free or taken, so the app can show taken times greyed out.</summary>
    public async Task<Result<IReadOnlyList<SlotStateView>>> GetDaySlotsAsync(Guid serviceId, DateOnly localDate, CancellationToken cancellationToken)
    {
        var service = await BookableServiceAsync(serviceId, cancellationToken);
        if (service is null)
        {
            return Guard.NotFound<IReadOnlyList<SlotStateView>>("service");
        }

        var (all, free) = await AvailabilityLookup.DaySlotsAsync(service, localDate, schedule, bookings, clock.UtcNow, cancellationToken);
        var freeStarts = free.Select(f => f.Start).ToHashSet();
        return Result.Ok<IReadOnlyList<SlotStateView>>(all.Select(s => new SlotStateView(s.Start, s.End, freeStarts.Contains(s.Start))).ToList());
    }

    public const int MaxDaysAtOnce = 31;

    /// <summary>Free and total times for each day from <paramref name="from"/>, for the day picker: full days and closed days can be shown as such.</summary>
    public async Task<Result<IReadOnlyList<DayAvailabilityView>>> GetDaysAsync(Guid serviceId, DateOnly from, int days, CancellationToken cancellationToken)
    {
        if (days is < 1 or > MaxDaysAtOnce)
        {
            return Result.Fail<IReadOnlyList<DayAvailabilityView>>(ErrorKind.Validation, "availability.days", $"Ask for 1 to {MaxDaysAtOnce} days.");
        }

        var service = await BookableServiceAsync(serviceId, cancellationToken);
        if (service is null)
        {
            return Guard.NotFound<IReadOnlyList<DayAvailabilityView>>("service");
        }

        var result = new List<DayAvailabilityView>(days);
        for (var i = 0; i < days; i++)
        {
            var date = from.AddDays(i);
            var (all, free) = await AvailabilityLookup.DaySlotsAsync(service, date, schedule, bookings, clock.UtcNow, cancellationToken);
            var tooLate = all.Count == 0 && date == CambodiaTime.Today(clock.UtcNow)
                && await AvailabilityLookup.HadTimesAsync(service, date, schedule, cancellationToken);
            result.Add(new DayAvailabilityView(date, free.Count, all.Count, tooLate));
        }

        return Result.Ok<IReadOnlyList<DayAvailabilityView>>(result);
    }

    /// <summary>An active service of a verified provider, or null.</summary>
    private async Task<ProviderService?> BookableServiceAsync(Guid serviceId, CancellationToken cancellationToken)
    {
        var service = await catalog.FindServiceAsync(serviceId, cancellationToken);
        if (service is null || !service.IsActive)
        {
            return null;
        }

        var provider = await providers.FindAsync(service.ProviderId, cancellationToken);
        return provider is { Status: ProviderStatus.Verified } ? service : null;
    }

    internal async Task<IReadOnlyList<TimeRange>> FreeSlotsAsync(ProviderService service, DateOnly localDate, CancellationToken cancellationToken) =>
        await AvailabilityLookup.FreeSlotsAsync(service, localDate, schedule, bookings, clock.UtcNow, cancellationToken);

    private async Task<IReadOnlyList<ProviderService>> PublicServicesAsync(Guid providerId, CancellationToken cancellationToken)
    {
        var services = await catalog.ListServicesAsync(providerId, activeOnly: true, cancellationToken);
        var visible = new List<ProviderService>();
        foreach (var service in services)
        {
            var category = await catalog.FindCategoryAsync(service.CategoryId, cancellationToken);
            if (category is { IsActive: true })
            {
                visible.Add(service);
            }
        }

        return visible;
    }
}

/// <summary>Loads hours, time off and taken slots for one day, then asks the domain which times are free.</summary>
internal static class AvailabilityLookup
{
    public static async Task<IReadOnlyList<TimeRange>> FreeSlotsAsync(ProviderService service, DateOnly localDate, IScheduleRepository schedule, IBookingRepository bookings, DateTimeOffset now, CancellationToken cancellationToken)
    {
        // The day runs midnight to midnight in Phnom Penh; storage takes the bounds in UTC.
        var dayStart = CambodiaTime.At(localDate, TimeOnly.MinValue).ToUniversalTime();
        var dayEnd = dayStart.AddDays(1);
        var hours = await schedule.ListHoursAsync(service.ProviderId, cancellationToken);
        var timeOff = await schedule.ListTimeOffAsync(service.ProviderId, dayStart, dayEnd, cancellationToken);
        var taken = await bookings.ListHoldingRangesAsync(service.ProviderId, dayStart, dayEnd, cancellationToken);
        var blocked = timeOff.Select(t => t.Range).Concat(taken);
        return Availability.FreeSlots(localDate, service.SlotLength, hours, blocked, now);
    }

    /// <summary>
    /// The times in the provider's hours that are not in their time off (all), and those that are also not taken by a booking (free).
    /// A time in "all" but not in "free" is taken by another customer.
    /// </summary>
    public static async Task<(IReadOnlyList<TimeRange> All, IReadOnlyList<TimeRange> Free)> DaySlotsAsync(ProviderService service, DateOnly localDate, IScheduleRepository schedule, IBookingRepository bookings, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var dayStart = CambodiaTime.At(localDate, TimeOnly.MinValue).ToUniversalTime();
        var dayEnd = dayStart.AddDays(1);
        var hours = await schedule.ListHoursAsync(service.ProviderId, cancellationToken);
        var timeOff = (await schedule.ListTimeOffAsync(service.ProviderId, dayStart, dayEnd, cancellationToken)).Select(t => t.Range).ToList();
        var taken = await bookings.ListHoldingRangesAsync(service.ProviderId, dayStart, dayEnd, cancellationToken);
        var all = Availability.FreeSlots(localDate, service.SlotLength, hours, timeOff, now);
        var free = Availability.FreeSlots(localDate, service.SlotLength, hours, timeOff.Concat(taken), now);
        return (all, free);
    }

    /// <summary>Whether the day had any time to book when it began: tells "too late for today" apart from "closed today".</summary>
    public static async Task<bool> HadTimesAsync(ProviderService service, DateOnly localDate, IScheduleRepository schedule, CancellationToken cancellationToken)
    {
        var dayStart = CambodiaTime.At(localDate, TimeOnly.MinValue).ToUniversalTime();
        var hours = await schedule.ListHoursAsync(service.ProviderId, cancellationToken);
        var timeOff = await schedule.ListTimeOffAsync(service.ProviderId, dayStart, dayStart.AddDays(1), cancellationToken);
        return Availability.FreeSlots(localDate, service.SlotLength, hours, timeOff.Select(t => t.Range), dayStart - Availability.MinimumLead).Count > 0;
    }

    public static async Task<bool> IsBookableAsync(ProviderService service, TimeRange slot, IScheduleRepository schedule, IBookingRepository bookings, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (slot.End - slot.Start != service.SlotLength)
        {
            return false;
        }

        var localDate = DateOnly.FromDateTime(CambodiaTime.ToLocal(slot.Start).DateTime);
        var free = await FreeSlotsAsync(service, localDate, schedule, bookings, now, cancellationToken);
        return free.Any(f => f.Start == slot.Start);
    }
}
