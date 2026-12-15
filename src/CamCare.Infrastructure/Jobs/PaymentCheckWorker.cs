using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using CamCare.Application.Abstractions;
using CamCare.Application.Common;
using CamCare.Application.Payments;

namespace CamCare.Infrastructure.Jobs;

/// <summary>
/// Every 10 seconds: asks Bakong about each pending KHQR payment, so a booking becomes paid even if the customer
/// closed the app after paying. Each payment is checked in its own scope, so one failure never blocks the others.
/// </summary>
internal sealed partial class PaymentCheckWorker(IServiceScopeFactory scopes, ILogger<PaymentCheckWorker> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        var gatewayWasDown = false;
        do
        {
            try
            {
                IReadOnlyList<Guid> pending;
                await using (var listScope = scopes.CreateAsyncScope())
                {
                    pending = await listScope.ServiceProvider.GetRequiredService<CheckPendingPaymentsHandler>().ListAsync(stoppingToken);
                }

                foreach (var id in pending)
                {
                    await using var scope = scopes.CreateAsyncScope();
                    try
                    {
                        var outcome = await scope.ServiceProvider.GetRequiredService<CheckPendingPaymentsHandler>().ConfirmOneAsync(id, stoppingToken);
                        gatewayWasDown = false;
                        switch (outcome)
                        {
                            case ConfirmOutcome.Paid:
                                LogPaid(logger, id);
                                break;
                            case ConfirmOutcome.Rejected:
                                LogRejected(logger, id);
                                break;
                            case ConfirmOutcome.PaidAfterBookingEnded:
                                LogLate(logger, id);
                                break;
                        }
                    }
                    catch (GatewayUnavailableException ex)
                    {
                        // Say it once, not every 10 seconds, then try again next round.
                        if (!gatewayWasDown)
                        {
                            LogGatewayDown(logger, ex.Message);
                            gatewayWasDown = true;
                        }

                        break;
                    }
                    catch (DataConflictException)
                    {
                        // The app checked the same payment at the same moment. Its answer stands.
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogFailed(logger, ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Payment {PaymentId} succeeded; its booking is paid.")]
    private static partial void LogPaid(ILogger logger, Guid paymentId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Payment {PaymentId}: a transfer arrived that does not match (amount, currency or account). The booking stays unpaid; refund the transfer.")]
    private static partial void LogRejected(ILogger logger, Guid paymentId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Payment {PaymentId}: paid after its booking had ended. Refund the customer.")]
    private static partial void LogLate(ILogger logger, Guid paymentId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Payment checks paused: {Reason}")]
    private static partial void LogGatewayDown(ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Error, Message = "The payment check run failed.")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
