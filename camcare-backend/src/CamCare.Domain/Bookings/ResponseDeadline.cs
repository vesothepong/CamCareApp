using CamCare.Domain.Scheduling;

namespace CamCare.Domain.Bookings;

/// <summary>
/// How long a provider has to answer a request: 2 hours (6 for a price request), counted only between 07:00 and 21:00 Cambodia time, so a
/// request sent at night waits for the morning. It always ends at least 1 hour before the job, so the customer is never
/// left waiting until the last moment, and never sooner than 15 minutes after the request.
/// </summary>
public static class ResponseDeadline
{
    public static readonly TimeSpan Window = TimeSpan.FromHours(2);

    /// <summary>For a price request: longer, because the provider may first ask the customer something in the chat.</summary>
    public static readonly TimeSpan QuoteWindow = TimeSpan.FromHours(6);
    public static readonly TimeSpan BeforeJob = TimeSpan.FromHours(1);
    public static readonly TimeSpan Minimum = TimeSpan.FromMinutes(15);
    public static readonly TimeOnly DayStarts = new(7, 0);
    public static readonly TimeOnly DayEnds = new(21, 0);

    public static DateTimeOffset For(DateTimeOffset requestedAt, DateTimeOffset? jobStart, TimeSpan window)
    {
        var deadline = AddDaytime(requestedAt, window);
        if (jobStart is { } start && start - BeforeJob < deadline)
        {
            deadline = start - BeforeJob;
        }

        var earliest = requestedAt + Minimum;
        return (deadline < earliest ? earliest : deadline).ToUniversalTime();
    }

    /// <summary>Adds time that only runs from 07:00 to 21:00 Cambodia time.</summary>
    public static DateTimeOffset AddDaytime(DateTimeOffset from, TimeSpan amount)
    {
        var cursor = CambodiaTime.ToLocal(from);
        var left = amount;
        while (left > TimeSpan.Zero)
        {
            var date = DateOnly.FromDateTime(cursor.DateTime);
            var dayStart = CambodiaTime.At(date, DayStarts);
            var dayEnd = CambodiaTime.At(date, DayEnds);
            if (cursor < dayStart)
            {
                cursor = dayStart;
            }
            else if (cursor >= dayEnd)
            {
                cursor = CambodiaTime.At(date.AddDays(1), DayStarts);
                continue;
            }

            var room = dayEnd - cursor;
            if (left <= room)
            {
                return (cursor + left).ToUniversalTime();
            }

            left -= room;
            cursor = CambodiaTime.At(date.AddDays(1), DayStarts);
        }

        return cursor.ToUniversalTime();
    }
}
