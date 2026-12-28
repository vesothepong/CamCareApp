using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using CamCare.Application.Common;
using CamCare.Application.Features.Bookings;

namespace CamCare.Infrastructure.Jobs;

/// <summary>
/// Once a minute: expires unanswered requests (2 hours) and unpaid holds (15 minutes), and confirms finished jobs
/// the customer did not confirm (48 hours). Safe to run on several servers: a booking changed by two at once fails
/// the row-version check on one of them, which simply tries again next minute.
/// </summary>
internal sealed partial class BookingTimeoutWorker(IServiceScopeFactory scopes, ILogger<BookingTimeoutWorker> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var changed = await scope.ServiceProvider.GetRequiredService<ProcessTimeoutsHandler>().HandleAsync(stoppingToken);
                if (changed > 0)
                {
                    LogApplied(logger, changed);
                }

                await CloseLateJobsAsync(stoppingToken);
            }
            catch (DataConflictException)
            {
                LogConflict(logger);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // One bad run must not stop the job for good.
                LogFailed(logger, ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    /// <summary>Paid jobs nobody closed. Each one that goes to an admin has a scope of its own, so one that fails holds up no other.</summary>
    private async Task CloseLateJobsAsync(CancellationToken stoppingToken)
    {
        IReadOnlyList<Guid> unanswered;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var late = scope.ServiceProvider.GetRequiredService<LateJobsHandler>();
            await late.RemindAsync(stoppingToken);
            await late.AskAsync(stoppingToken);
            unanswered = await late.ListUnansweredAsync(stoppingToken);
        }

        foreach (var id in unanswered)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<LateJobsHandler>().ToAdminAsync(id, stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogFailed(logger, ex);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Booking time limits applied to {Count} bookings.")]
    private static partial void LogApplied(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "A booking changed during the time-limit run; it will be retried next minute.")]
    private static partial void LogConflict(ILogger logger);

    [LoggerMessage(Level = LogLevel.Error, Message = "The booking time-limit run failed.")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
