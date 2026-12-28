using CamCare.Application.Abstractions;
using CamCare.Application.Features.Alerts;
using CamCare.Application.Features.Chat;
using CamCare.Application.Features.MoneySafety;
using CamCare.Domain;
using CamCare.Domain.Bookings;

namespace CamCare.Application.Features.Bookings;

/// <summary>
/// Follows paid jobs until they are done. Both sides are reminded shortly before. When nobody starts the job or marks it done: one hour late the provider is reminded, a day late the customer is asked if
/// the job was done, and 2 days without an answer later an admin decides. The app never decides about the money by itself.
/// </summary>
public sealed class LateJobsHandler(
    IBookingRepository bookings,
    IMoneyStore money,
    IExtraWorkRepository extras,
    BookingChatPoster chat,
    IAuditLog audit,
    IUnitOfWork unitOfWork,
    IAlerts alerts,
    IClock clock)
{
    /// <summary>Written as the reason of the report the app opens by itself. The apps show their own words for it.</summary>
    public const string Reason = "Nobody said if this job was done, so CamCare checks it.";

    public const int BatchSize = 200;

    /// <summary>Only jobs that became late in the last hour are looked at for a reminder; the alert service sends each once.</summary>
    private static readonly TimeSpan ReminderPeriod = TimeSpan.FromHours(1);

    public static bool IsAutomatic(string reason) => reason == Reason;

    /// <summary>"Your job is today at 2:00 PM", to both sides, once.</summary>
    public async Task RemindAsync(CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        foreach (var job in await bookings.ListPaidJobsAsync(now, now + JobReminder.Longest, BatchSize, cancellationToken))
        {
            if (JobReminder.IsDue(job.ScheduledStart!.Value, job.StatusChangedAt, now))
            {
                await alerts.BookingAsync(job, BookingAlert.JobSoon, cancellationToken);
            }
        }
    }

    /// <summary>Reminds providers and asks customers.</summary>
    public async Task<int> AskAsync(CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        foreach (var job in await bookings.ListLateJobsAsync(now - Booking.RemindAfter - ReminderPeriod, now - Booking.RemindAfter, BatchSize, cancellationToken))
        {
            await alerts.BookingAsync(job, job.Status == BookingStatus.Paid ? BookingAlert.StartReminder : BookingAlert.DoneReminder, cancellationToken);
        }

        var asked = (await bookings.ListLateJobsAsync(null, now - Booking.AskAfter, BatchSize, cancellationToken)).Where(job => job.AskIfDone(now)).ToList();
        if (asked.Count == 0)
        {
            return 0;
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        foreach (var job in asked)
        {
            await alerts.BookingAsync(job, BookingAlert.AskIfDone, cancellationToken);
        }

        return asked.Count;
    }

    public Task<IReadOnlyList<Guid>> ListUnansweredAsync(CancellationToken cancellationToken) =>
        bookings.ListUnansweredJobsAsync(clock.UtcNow - Booking.AnswerWindow, BatchSize, cancellationToken);

    /// <summary>One job goes to the admins, in its own transaction. False when someone acted in the meantime.</summary>
    public async Task<bool> ToAdminAsync(Guid bookingId, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        if (await bookings.FindAsync(bookingId, cancellationToken) is not { IsAsked: true } job || now - job.DoneAskedAt < Booking.AnswerWindow)
        {
            return false;
        }

        job.OpenDispute(now);
        (await extras.FindOpenAsync(bookingId, cancellationToken))?.Withdraw(now);
        await unitOfWork.CheckpointAsync(cancellationToken);
        if (await money.OpenDisputeAsync(bookingId, job.CustomerId, Reason, now, cancellationToken) is null)
        {
            return false;
        }

        await chat.NoteAsync(job, job.CustomerId, Reason, null, now, cancellationToken);
        await audit.RecordAsync(null, "dispute.opened_automatically", "booking", bookingId, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await chat.PublishAsync(cancellationToken);
        await alerts.BookingAsync(job, BookingAlert.JobToAdmin, cancellationToken);
        return true;
    }
}
