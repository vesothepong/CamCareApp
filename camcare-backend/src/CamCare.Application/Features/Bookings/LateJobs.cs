using CamCare.Application.Abstractions;
using CamCare.Application.Features.Alerts;
using CamCare.Application.Features.Chat;
using CamCare.Application.Features.MoneySafety;
using CamCare.Domain;
using CamCare.Domain.Bookings;

namespace CamCare.Application.Features.Bookings;

/// <summary>
/// Follows paid jobs until they are done. Both sides are reminded shortly before, and the customer hears it when the provider
/// has not said that they are coming. When nobody starts the job: 15 minutes late the provider is told, 30 minutes late the
/// customer is asked if they came. A job that is not marked done is reminded of an hour after its end. A day late the customer
/// is asked if the job was done, and 2 days without an answer later an admin decides. The app never decides about the money by itself.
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

    /// <summary>The provider has just been told of the job, so they are not asked again at once.</summary>
    private static readonly TimeSpan JustPaid = TimeSpan.FromMinutes(10);

    public static bool IsAutomatic(string reason) => reason == Reason;

    /// <summary>The provider is asked once more if they are coming, half an hour before the customer hears that they didn't say so.</summary>
    private static readonly TimeSpan AskComingBefore = Booking.UnconfirmedBefore + TimeSpan.FromMinutes(30);

    /// <summary>"Your job is today at 2:00 PM", to both sides, once. Then "are you coming?", and without an answer the customer hears it.</summary>
    public async Task RemindAsync(CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        foreach (var job in await bookings.ListPaidJobsAsync(now, now + JobReminder.Longest, BatchSize, cancellationToken))
        {
            if (JobReminder.IsDue(job.ScheduledStart!.Value, job.StatusChangedAt, now))
            {
                await alerts.BookingAsync(job, BookingAlert.JobSoon, cancellationToken);
            }

            if (now >= job.UnconfirmedFrom)
            {
                await alerts.BookingAsync(job, BookingAlert.NotConfirmed, cancellationToken);
            }
            else if (job.ConfirmFrom is not null && now >= job.ScheduledStart - AskComingBefore && now - job.StatusChangedAt >= JustPaid)
            {
                await alerts.BookingAsync(job, BookingAlert.AskComing, cancellationToken);
            }
        }
    }

    /// <summary>Reminds providers and asks customers.</summary>
    public async Task<int> AskAsync(CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        await LateAsync(BookingStatus.Paid, Booking.LateAfter, BookingAlert.StartReminder);
        await LateAsync(BookingStatus.Paid, Booking.AskCameAfter, BookingAlert.AskIfCame);
        await LateAsync(BookingStatus.InProgress, Booking.RemindAfter, BookingAlert.DoneReminder);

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

        async Task LateAsync(BookingStatus status, TimeSpan after, BookingAlert alert)
        {
            foreach (var job in (await bookings.ListLateJobsAsync(now - after - ReminderPeriod, now - after, BatchSize, cancellationToken)).Where(job => job.Status == status))
            {
                await alerts.BookingAsync(job, alert, cancellationToken);
            }
        }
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
