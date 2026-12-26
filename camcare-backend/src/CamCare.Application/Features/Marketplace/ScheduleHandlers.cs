using CamCare.Application.Abstractions;
using CamCare.Application.Common;
using CamCare.Domain.Bookings;
using CamCare.Domain.Common;
using CamCare.Domain.Scheduling;

namespace CamCare.Application.Features.Marketplace;

public sealed record HoursBlock(DayOfWeek Weekday, TimeOnly Start, TimeOnly End);

public sealed record TimeOffView(Guid Id, DateTimeOffset StartsAt, DateTimeOffset EndsAt, string? Reason);

public sealed record ScheduleView(IReadOnlyList<HoursBlock> WorkingHours, IReadOnlyList<TimeOffView> TimeOff, IReadOnlyList<string> Districts)
{
    /// <summary>The provider's base and how far they travel; null until they set it.</summary>
    public WorkAreaView? WorkArea { get; init; }

    /// <summary>Customers book fixed-price services at once, by paying; off means every request waits for an answer.</summary>
    public bool InstantBooking { get; init; }
}

public sealed record WorkAreaView(decimal Latitude, decimal Longitude, int RadiusKm);

/// <summary>A verified provider sets weekly hours, time off and where they work (UC-15).</summary>
public sealed class ScheduleHandler(ICurrentUser user, IProviderDirectory directory, IProviderApplicationRepository providers, IScheduleRepository schedule, IUnitOfWork unitOfWork, IClock clock)
{
    public const int MaxDistricts = 30;

    public async Task<Result<ScheduleView>> GetMineAsync(CancellationToken cancellationToken)
    {
        var (denied, providerId) = await Guard.VerifiedProviderAsync(user, directory, cancellationToken);
        return denied is not null ? Guard.Fail<ScheduleView>(denied) : Result.Ok(await LoadAsync(providerId, cancellationToken));
    }

    public async Task<Result<ScheduleView>> SetHoursAsync(IReadOnlyList<HoursBlock> blocks, CancellationToken cancellationToken)
    {
        var (denied, providerId) = await Guard.VerifiedProviderAsync(user, directory, cancellationToken);
        if (denied is not null)
        {
            return Guard.Fail<ScheduleView>(denied);
        }

        var hours = blocks.Select(b => WorkingHours.Create(providerId, b.Weekday, b.Start, b.End)).ToList();
        WorkingHours.ValidateWeek(hours);
        await schedule.ReplaceHoursAsync(providerId, hours, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Ok(await LoadAsync(providerId, cancellationToken));
    }

    public async Task<Result<ScheduleView>> SetDistrictsAsync(IReadOnlyList<string> districts, CancellationToken cancellationToken)
    {
        var (denied, providerId) = await Guard.VerifiedProviderAsync(user, directory, cancellationToken);
        if (denied is not null)
        {
            return Guard.Fail<ScheduleView>(denied);
        }

        var unique = districts.Where(d => !string.IsNullOrWhiteSpace(d)).Select(d => d.Trim()).DistinctBy(d => d.ToUpperInvariant()).ToList();
        if (unique.Count is 0 or > MaxDistricts)
        {
            return Result.Fail<ScheduleView>(ErrorKind.Validation, "area.count", $"Choose between 1 and {MaxDistricts} districts.");
        }

        await schedule.ReplaceAreasAsync(providerId, unique.Select(d => ServiceArea.Create(providerId, d)).ToList(), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Ok(await LoadAsync(providerId, cancellationToken));
    }

    /// <summary>Sets the base on the map and the distance from it. From then on this decides who can book, not the districts.</summary>
    public async Task<Result<ScheduleView>> SetWorkAreaAsync(decimal latitude, decimal longitude, int radiusKm, CancellationToken cancellationToken)
    {
        var (denied, providerId) = await Guard.VerifiedProviderAsync(user, directory, cancellationToken);
        if (denied is not null)
        {
            return Guard.Fail<ScheduleView>(denied);
        }

        var place = new MapPin(latitude, longitude);
        if (await schedule.FindWorkAreaAsync(providerId, cancellationToken) is { } area)
        {
            area.Change(place, radiusKm, clock.UtcNow);
        }
        else
        {
            await schedule.AddWorkAreaAsync(WorkArea.Create(providerId, place, radiusKm, clock.UtcNow), cancellationToken);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Ok(await LoadAsync(providerId, cancellationToken));
    }

    public async Task<Result<ScheduleView>> SetInstantBookingAsync(bool enabled, CancellationToken cancellationToken)
    {
        var (denied, providerId) = await Guard.VerifiedProviderAsync(user, directory, cancellationToken);
        if (denied is not null)
        {
            return Guard.Fail<ScheduleView>(denied);
        }

        var provider = await providers.FindAsync(providerId, cancellationToken);
        if (provider is null)
        {
            return Guard.NotFound<ScheduleView>("provider");
        }

        provider.SetInstantBooking(enabled, clock.UtcNow);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Ok(await LoadAsync(providerId, cancellationToken));
    }

    public async Task<Result<TimeOffView>> AddTimeOffAsync(DateTimeOffset start, DateTimeOffset end, string? reason, CancellationToken cancellationToken)
    {
        var (denied, providerId) = await Guard.VerifiedProviderAsync(user, directory, cancellationToken);
        if (denied is not null)
        {
            return Guard.Fail<TimeOffView>(denied);
        }

        var timeOff = TimeOff.Create(providerId, new TimeRange(start, end), reason, clock.UtcNow);
        await schedule.AddTimeOffAsync(timeOff, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Ok(new TimeOffView(timeOff.Id, timeOff.StartsAt, timeOff.EndsAt, timeOff.Reason));
    }

    public async Task<Result<bool>> RemoveTimeOffAsync(Guid id, CancellationToken cancellationToken)
    {
        var (denied, providerId) = await Guard.VerifiedProviderAsync(user, directory, cancellationToken);
        if (denied is not null)
        {
            return Guard.Fail<bool>(denied);
        }

        var timeOff = await schedule.FindTimeOffAsync(id, cancellationToken);
        if (timeOff is null || timeOff.ProviderId != providerId)
        {
            return Guard.NotFound<bool>("time_off");
        }

        schedule.RemoveTimeOff(timeOff);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Ok(true);
    }

    private async Task<ScheduleView> LoadAsync(Guid providerId, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        var hours = await schedule.ListHoursAsync(providerId, cancellationToken);
        var timeOff = await schedule.ListTimeOffAsync(providerId, now, now.AddDays(Availability.MaxDaysAhead + 30), cancellationToken);
        var areas = await schedule.ListAreasAsync(providerId, cancellationToken);
        var workArea = await schedule.FindWorkAreaAsync(providerId, cancellationToken);
        return new ScheduleView(
            hours.OrderBy(h => h.Weekday).ThenBy(h => h.StartTime).Select(h => new HoursBlock(h.Weekday, h.StartTime, h.EndTime)).ToList(),
            timeOff.OrderBy(t => t.StartsAt).Select(t => new TimeOffView(t.Id, t.StartsAt, t.EndsAt, t.Reason)).ToList(),
            areas.Select(a => a.District).OrderBy(d => d, StringComparer.Ordinal).ToList())
        {
            WorkArea = workArea is null ? null : new WorkAreaView(workArea.Latitude, workArea.Longitude, workArea.RadiusKm),
            InstantBooking = await directory.BooksInstantlyAsync(providerId, cancellationToken),
        };
    }
}
