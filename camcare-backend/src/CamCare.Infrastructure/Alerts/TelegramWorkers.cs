using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using CamCare.Application.Features.Alerts;

namespace CamCare.Infrastructure.Alerts;

/// <summary>
/// Reads what people send the bot, by long polling: no public address or webhook is needed, so it works on a laptop.
/// Only one program may read a bot at a time; a second one gets "409 Conflict" and waits.
/// </summary>
internal sealed partial class TelegramUpdatesWorker(ITelegramApi api, IServiceScopeFactory scopes, ILogger<TelegramUpdatesWorker> logger) : BackgroundService
{
    private const int PollSeconds = 25;
    private static readonly TimeSpan PauseAfterError = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        long offset = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var updates = await api.GetUpdatesAsync(offset, PollSeconds, stoppingToken);
                foreach (var update in updates)
                {
                    // Asking with a higher offset next time tells Telegram these were handled.
                    offset = Math.Max(offset, update.UpdateId + 1);
                    if (update.ChatId == 0)
                    {
                        continue;
                    }

                    try
                    {
                        await using var scope = scopes.CreateAsyncScope();
                        await scope.ServiceProvider.GetRequiredService<TelegramBotHandler>().HandleAsync(update, stoppingToken);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        LogUpdateFailed(logger, ex.GetType().Name);
                    }
                }
            }
            catch (TelegramApiException ex)
            {
                LogRefused(logger, ex.Status);
                await Task.Delay(ex.Status == 401 ? TimeSpan.FromMinutes(5) : PauseAfterError, stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Usually no internet for a moment. The type is logged, not the message, which could hold the bot's address.
                LogPollFailed(logger, ex.GetType().Name);
                await Task.Delay(PauseAfterError, stoppingToken);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Telegram refused the bot ({Status}). 401: check TELEGRAM_BOT_TOKEN. 409: another program is reading this bot.")]
    private static partial void LogRefused(ILogger logger, int status);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not reach Telegram ({Error}); trying again soon.")]
    private static partial void LogPollFailed(ILogger logger, string error);

    [LoggerMessage(Level = LogLevel.Error, Message = "A message to the Telegram bot could not be handled ({Error}).")]
    private static partial void LogUpdateFailed(ILogger logger, string error);
}

/// <summary>Every few seconds, sends the alerts waiting for people who linked Telegram.</summary>
internal sealed partial class TelegramDeliveryWorker(IServiceScopeFactory scopes, ILogger<TelegramDeliveryWorker> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var sent = await scope.ServiceProvider.GetRequiredService<TelegramDeliveryHandler>().HandleAsync(stoppingToken);
                if (sent > 0)
                {
                    LogSent(logger, sent);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogFailed(logger, ex);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Sent {Count} alerts to Telegram.")]
    private static partial void LogSent(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Error, Message = "Sending alerts to Telegram failed; trying again soon.")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}

/// <summary>Alerts that could not be written go to the log. The action that caused them has already succeeded.</summary>
internal sealed partial class LoggedAlertProblems(ILogger<LoggedAlertProblems> logger) : IAlertProblems
{
    public void Report(string what, Exception exception) => LogFailed(logger, what, exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not write the {What}.")]
    private static partial void LogFailed(ILogger logger, string what, Exception exception);
}
