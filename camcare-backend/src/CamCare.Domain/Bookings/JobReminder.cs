using CamCare.Domain.Scheduling;

namespace CamCare.Domain.Bookings;

/// <summary>When both sides are reminded of a paid job: 2 hours before it, or at 20:00 the evening before when that is too early in the morning.</summary>
public static class JobReminder
{
    public static readonly TimeSpan Before = TimeSpan.FromHours(2);

    /// <summary>Someone who paid this close to the reminder still knows when the job is.</summary>
    public static readonly TimeSpan JustPaid = TimeSpan.FromHours(1);

    private static readonly TimeOnly Morning = new(7, 0);
    private static readonly TimeOnly Evening = new(20, 0);

    /// <summary>The reminder can never be longer before the job than this.</summary>
    public static readonly TimeSpan Longest = TimeSpan.FromHours(13);

    public static DateTimeOffset At(DateTimeOffset start)
    {
        var early = CambodiaTime.ToLocal(start - Before);
        var date = DateOnly.FromDateTime(CambodiaTime.ToLocal(start).DateTime);
        return early >= CambodiaTime.At(date, Morning) ? early : CambodiaTime.At(date.AddDays(-1), Evening);
    }

    public static bool IsDue(DateTimeOffset start, DateTimeOffset paidAt, DateTimeOffset now)
    {
        var at = At(start);
        return now >= at && now < start && at - paidAt >= JustPaid;
    }
}
