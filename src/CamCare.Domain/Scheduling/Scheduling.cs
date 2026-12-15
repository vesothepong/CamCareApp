using CamCare.Domain.Common;

namespace CamCare.Domain.Scheduling;

/// <summary>Cambodia uses UTC+7 all year, with no daylight saving time. Working hours are entered in this local time.</summary>
public static class CambodiaTime
{
    public static readonly TimeSpan Offset = TimeSpan.FromHours(7);

    public static DateTimeOffset ToLocal(DateTimeOffset time) => time.ToOffset(Offset);

    public static DateTimeOffset At(DateOnly date, TimeOnly time) => new(date.ToDateTime(time), Offset);

    public static DateOnly Today(DateTimeOffset now) => DateOnly.FromDateTime(ToLocal(now).DateTime);
}

/// <summary>One block of a provider's weekly hours, for example Monday 08:00 to 12:00.</summary>
public sealed class WorkingHours : Entity
{
    private WorkingHours()
    {
    }

    public Guid ProviderId { get; private set; }
    public DayOfWeek Weekday { get; private set; }
    public TimeOnly StartTime { get; private set; }
    public TimeOnly EndTime { get; private set; }

    public static WorkingHours Create(Guid providerId, DayOfWeek weekday, TimeOnly start, TimeOnly end)
    {
        if (end <= start)
        {
            throw new DomainException("hours.order", "Working hours must end after they start.");
        }

        if ((end - start) < TimeSpan.FromMinutes(30))
        {
            throw new DomainException("hours.too_short", "A block of working hours must be at least 30 minutes long.");
        }

        return new WorkingHours { ProviderId = providerId, Weekday = weekday, StartTime = start, EndTime = end };
    }

    /// <summary>Checks a whole weekly plan: at most four blocks a day, and no two blocks on one day may overlap.</summary>
    public static void ValidateWeek(IReadOnlyCollection<WorkingHours> blocks)
    {
        foreach (var day in blocks.GroupBy(b => b.Weekday))
        {
            var ordered = day.OrderBy(b => b.StartTime).ToList();
            if (ordered.Count > 4)
            {
                throw new DomainException("hours.too_many", "Use at most four blocks of hours per day.");
            }

            for (var i = 1; i < ordered.Count; i++)
            {
                if (ordered[i].StartTime < ordered[i - 1].EndTime)
                {
                    throw new DomainException("hours.overlap", $"Two blocks of hours overlap on {day.Key}.");
                }
            }
        }
    }
}

/// <summary>Time a provider cannot work, such as a holiday. It blocks bookings.</summary>
public sealed class TimeOff : Entity
{
    private TimeOff()
    {
    }

    public Guid ProviderId { get; private set; }
    public DateTimeOffset StartsAt { get; private set; }
    public DateTimeOffset EndsAt { get; private set; }
    public string? Reason { get; private set; }

    public TimeRange Range => new(StartsAt, EndsAt);

    public static TimeOff Create(Guid providerId, TimeRange range, string? reason, DateTimeOffset now)
    {
        if (range.End <= now)
        {
            throw new DomainException("time_off.past", "Time off must end in the future.");
        }

        if (range.End - range.Start > TimeSpan.FromDays(90))
        {
            throw new DomainException("time_off.too_long", "Time off can last at most 90 days at once.");
        }

        if (reason is { Length: > 200 })
        {
            throw new DomainException("time_off.reason", "Keep the reason under 200 characters.");
        }

        return new TimeOff { ProviderId = providerId, StartsAt = range.Start, EndsAt = range.End, Reason = reason?.Trim() };
    }
}

/// <summary>A district a provider works in.</summary>
public sealed class ServiceArea : Entity
{
    private ServiceArea()
    {
    }

    public Guid ProviderId { get; private set; }
    public string District { get; private set; } = null!;

    public static ServiceArea Create(Guid providerId, string district)
    {
        if (string.IsNullOrWhiteSpace(district) || district.Trim().Length > 60)
        {
            throw new DomainException("area.district", "Give a district name of up to 60 characters.");
        }

        return new ServiceArea { ProviderId = providerId, District = district.Trim() };
    }
}

/// <summary>Works out which start times a customer can choose. Pure logic: the caller supplies the hours, time off and taken slots.</summary>
public static class Availability
{
    public static readonly TimeSpan Step = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan MinimumLead = TimeSpan.FromHours(2);
    public const int MaxDaysAhead = 60;

    public static IReadOnlyList<TimeRange> FreeSlots(
        DateOnly localDate,
        TimeSpan duration,
        IEnumerable<WorkingHours> weeklyHours,
        IEnumerable<TimeRange> blocked,
        DateTimeOffset now)
    {
        var blockedList = blocked.ToList();
        if (localDate < CambodiaTime.Today(now) || localDate > CambodiaTime.Today(now).AddDays(MaxDaysAhead))
        {
            return [];
        }

        var earliest = now + MinimumLead;
        var slots = new List<TimeRange>();
        foreach (var block in weeklyHours.Where(h => h.Weekday == localDate.DayOfWeek).OrderBy(h => h.StartTime))
        {
            var start = CambodiaTime.At(localDate, block.StartTime);
            var blockEnd = CambodiaTime.At(localDate, block.EndTime);
            for (; start + duration <= blockEnd; start += Step)
            {
                var slot = new TimeRange(start, start + duration);
                if (slot.Start >= earliest && !blockedList.Any(b => b.Overlaps(slot)))
                {
                    slots.Add(slot);
                }
            }
        }

        return slots;
    }

    /// <summary>A requested slot is bookable if it starts on a free step inside one block of working hours.</summary>
    public static bool IsBookable(TimeRange slot, IEnumerable<WorkingHours> weeklyHours, IEnumerable<TimeRange> blocked, DateTimeOffset now)
    {
        var localDate = DateOnly.FromDateTime(CambodiaTime.ToLocal(slot.Start).DateTime);
        return FreeSlots(localDate, slot.End - slot.Start, weeklyHours, blocked, now).Any(free => free.Start == slot.Start);
    }
}
