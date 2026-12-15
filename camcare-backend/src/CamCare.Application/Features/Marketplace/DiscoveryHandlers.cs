using CamCare.Application.Abstractions;
using CamCare.Application.Common;
using CamCare.Domain;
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
    IReadOnlyList<ServiceView> Services);

/// <summary>Search, provider profiles and free times. All public: customers browse before they sign in (UC-02, UC-03).</summary>
public sealed class DiscoveryHandler(
    IProviderSearch search,
    IProviderApplicationRepository providers,
    ICatalogRepository catalog,
    IScheduleRepository schedule,
    IBookingRepository bookings,
    IClock clock)
{
    public const int MaxPageSize = 50;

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

        return Result.Ok(await search.SearchAsync(query with { District = string.IsNullOrWhiteSpace(query.District) ? null : query.District.Trim() }, cancellationToken));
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
            services.Select(s => ServiceView.From(s, language)).ToList()));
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
