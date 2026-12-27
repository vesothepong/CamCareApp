using CamCare.Domain;
using CamCare.Domain.Bookings;
using CamCare.Domain.Common;

namespace CamCare.Application.Features.Bookings;

/// <summary>
/// Keeps one customer from sending the same request again and again. Different customers may still ask for the same
/// time: the provider chooses, and the time belongs to the one who is accepted and pays.
/// </summary>
public static class RequestLimits
{
    /// <summary>How many requests one customer may have waiting for an answer, over all providers.</summary>
    public const int MaxWaiting = 5;

    /// <summary>How many providers one price request can go to.</summary>
    public const int MaxProviders = 3;

    /// <summary>Why a new request is refused, or null when it is fine. A price request to several providers counts as one.</summary>
    public static (string Code, string Message)? Check(IReadOnlyCollection<Booking> open, Guid providerId, Guid serviceId, TimeRange? slot) =>
        AlreadyAsked(open, providerId, serviceId, slot) is { } asked
            ? asked
            : open.Where(b => b.Status == BookingStatus.Requested).Select(b => b.RequestGroupId ?? b.Id).Distinct().Count() >= MaxWaiting
                ? ("booking.too_many_waiting", $"You have {MaxWaiting} requests waiting for an answer. Wait for one, or cancel one, before you send another.")
                : null;

    /// <summary>The customer already has a booking or request with this provider that would clash with a new one.</summary>
    public static (string Code, string Message)? AlreadyAsked(IReadOnlyCollection<Booking> open, Guid providerId, Guid serviceId, TimeRange? slot)
    {
        var withProvider = open.Where(b => b.ProviderId == providerId).ToList();

        // The same time with the same provider, for any of their services.
        if (slot is { } wanted && withProvider.FirstOrDefault(b => b.Slot is { } taken && taken.Overlaps(wanted)) is { } same)
        {
            return ("booking.already_requested", $"You already have booking {same.Code} with this provider at that time. Choose another time, or open that booking.");
        }

        // No time on one of the two (quotation services): they may well be the same job, so one at a time until it is paid.
        if (withProvider.FirstOrDefault(b => b.ServiceId == serviceId && (slot is null || b.Slot is null) && !BookingStateMachine.IsPaidJob(b.Status)) is { } waiting)
        {
            return ("booking.already_requested", $"You already asked this provider for this service: booking {waiting.Code}. Open it to follow the answer.");
        }

        return null;
    }
}

/// <summary>
/// When a job is paid, the other customers who asked for the same time cannot be accepted any more: their requests, and
/// prices sent for that time, are closed and they are told at once, so they can choose another time or provider.
/// </summary>
public static class TakenTimes
{
    public const string Reason = "The provider took another booking for this time.";

    public const int BatchSize = 200;

    public static async Task<int> CloseAsync(Abstractions.IBookingRepository bookings, Abstractions.IUnitOfWork unitOfWork, Alerts.IAlerts alerts, Chat.BookingChatPoster chat, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var requests = await bookings.ListRequestsForTakenTimesAsync(BatchSize, cancellationToken);
        if (requests.Count == 0)
        {
            return 0;
        }

        foreach (var request in requests)
        {
            request.Decline(Reason, now);
            if (request.BookingType == BookingType.QuoteBased)
            {
                await chat.NoteAsync(request, request.ProviderId, Reason, null, now, cancellationToken);
            }
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        await chat.PublishAsync(cancellationToken);
        foreach (var request in requests)
        {
            await alerts.BookingAsync(request, Alerts.BookingAlert.TimeTaken, cancellationToken);
        }

        return requests.Count;
    }
}
