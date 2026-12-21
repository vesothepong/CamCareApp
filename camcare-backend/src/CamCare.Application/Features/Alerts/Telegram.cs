using System.Security.Cryptography;
using System.Text;
using CamCare.Application.Abstractions;
using CamCare.Application.Common;
using CamCare.Application.Features.Marketplace;

namespace CamCare.Application.Features.Alerts;

public sealed record TelegramStatusView(bool Available, bool Linked, DateTimeOffset? LinkedAt, string? BotUsername);

public sealed record TelegramLinkView(string Url, DateTimeOffset ExpiresAt);

/// <summary>
/// Connects someone's Telegram to their CamCare account with a one-time link. The person opens the link, Telegram
/// sends the bot "/start code", and the bot links that chat. The code works once and for 10 minutes; only its hash is kept.
/// </summary>
public sealed class TelegramLinkHandler(ICurrentUser user, INotificationStore store, ISecureRandom random, TelegramSettings settings, IClock clock)
{
    public static readonly TimeSpan CodeLife = TimeSpan.FromMinutes(10);

    public async Task<Result<TelegramStatusView>> GetAsync(CancellationToken cancellationToken)
    {
        if (Guard.SignedIn(user, out var userId) is { } denied)
        {
            return Guard.Fail<TelegramStatusView>(denied);
        }

        var linkedAt = await store.FindLinkAsync(userId, cancellationToken);
        return Result.Ok(new TelegramStatusView(settings.Enabled, linkedAt is not null, linkedAt, settings.Enabled ? settings.BotUsername!.TrimStart('@') : null));
    }

    public async Task<Result<TelegramLinkView>> CreateLinkAsync(CancellationToken cancellationToken)
    {
        if (Guard.SignedIn(user, out var userId) is { } denied)
        {
            return Guard.Fail<TelegramLinkView>(denied);
        }

        if (!settings.Enabled)
        {
            return Result.Fail<TelegramLinkView>(ErrorKind.Conflict, "telegram.off", "Telegram alerts are not set up on this server yet.");
        }

        var code = random.Token();
        var expiresAt = clock.UtcNow + CodeLife;
        await store.SaveLinkCodeAsync(userId, TelegramCodes.Hash(code), expiresAt, cancellationToken);
        return Result.Ok(new TelegramLinkView($"https://t.me/{settings.BotUsername!.TrimStart('@')}?start={code}", expiresAt));
    }

    public async Task<Result<TelegramStatusView>> UnlinkAsync(CancellationToken cancellationToken)
    {
        if (Guard.SignedIn(user, out var userId) is { } denied)
        {
            return Guard.Fail<TelegramStatusView>(denied);
        }

        await store.UnlinkUserAsync(userId, cancellationToken);
        return await GetAsync(cancellationToken);
    }
}

public static class TelegramCodes
{
    public static string Hash(string code) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("camcare-telegram:" + code)));
}

/// <summary>Answers what people send the bot. It only links, unlinks and explains: replies to customers happen in CamCare.</summary>
public sealed class TelegramBotHandler(INotificationStore store, IUserRepository users, ITelegramApi api, IClock clock)
{
    public const string Welcome =
        "សួស្តី! ដើម្បីទទួលការជូនដំណឹងពី CamCare នៅទីនេះ សូមបើក ការជូនដំណឹង Telegram ក្នុងកម្មវិធី CamCare (ប្រវត្តិរូប) ឬលើគេហទំព័រអ្នកផ្តល់សេវា (ការកំណត់) ហើយចុច ភ្ជាប់ Telegram។\n\n"
        + "Hi! To get CamCare alerts here, open Telegram alerts in the CamCare app (Profile) or on the provider website (Settings), and tap Connect Telegram.";

    public const string BadCode =
        "តំណនេះផុតកំណត់ ឬត្រូវបានប្រើរួចហើយ។ សូមបង្កើតតំណថ្មីនៅក្នុង CamCare។\n\n"
        + "That link has expired or was already used. Make a new one in CamCare.";

    public const string Stopped =
        "ការជូនដំណឹង Telegram ត្រូវបានបិទ។ អ្នកអាចភ្ជាប់ម្តងទៀតពី CamCare។\n\n"
        + "Telegram alerts are off. You can connect again from CamCare.";

    public const string OnlyAlerts =
        "Bot នេះផ្ញើតែការជូនដំណឹងប៉ុណ្ណោះ។ សូមបើកកម្មវិធី CamCare ដើម្បីអាន និងឆ្លើយសារ។ ផ្ញើ /stop ដើម្បីបិទការជូនដំណឹង។\n\n"
        + "This bot only sends CamCare alerts. Open the CamCare app to read and answer messages. Send /stop to turn alerts off.";

    public static string Linked(string language) => language == "en"
        ? "Connected. CamCare will send your booking alerts here. Send /stop to turn them off."
        : "បានភ្ជាប់។ CamCare នឹងផ្ញើការជូនដំណឹងអំពីការកក់មកទីនេះ។ ផ្ញើ /stop ដើម្បីបិទ។";

    public async Task HandleAsync(TelegramUpdate update, CancellationToken cancellationToken)
    {
        var text = update.Text?.Trim() ?? "";
        string reply;
        if (text.StartsWith("/start", StringComparison.Ordinal))
        {
            var code = text.Length > 6 ? text[6..].Trim() : "";
            if (code.Length == 0)
            {
                reply = Welcome;
            }
            else
            {
                var userId = await store.ConsumeLinkCodeAsync(TelegramCodes.Hash(code), update.ChatId, clock.UtcNow, cancellationToken);
                reply = userId is { } id ? Linked((await users.FindByIdAsync(id, cancellationToken))?.Language ?? "km") : BadCode;
            }
        }
        else if (text.StartsWith("/stop", StringComparison.Ordinal))
        {
            await store.UnlinkChatAsync(update.ChatId, cancellationToken);
            reply = Stopped;
        }
        else
        {
            reply = OnlyAlerts;
        }

        await api.SendAsync(update.ChatId, reply, cancellationToken);
    }
}

/// <summary>Sends waiting alerts to linked Telegram chats, oldest first. Run every few seconds by a background job.</summary>
public sealed class TelegramDeliveryHandler(INotificationStore store, ITelegramApi api, IClock clock)
{
    /// <summary>Alerts older than this are not sent: they are stale by then and wait in the app's inbox instead.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromHours(6);

    public const int BatchSize = 25;

    public static string Text(TelegramOutgoing alert) =>
        string.IsNullOrWhiteSpace(alert.Body) ? alert.Title + "\n\nCamCare" : alert.Title + "\n" + alert.Body + "\n\nCamCare";

    public async Task<int> HandleAsync(CancellationToken cancellationToken)
    {
        var due = await store.ListForTelegramAsync(clock.UtcNow - MaxAge, BatchSize, cancellationToken);
        var sent = 0;
        foreach (var alert in due)
        {
            switch (await api.SendAsync(alert.ChatId, Text(alert), cancellationToken))
            {
                case TelegramSendResult.Sent:
                    await store.MarkSentAsync(alert.NotificationId, clock.UtcNow, cancellationToken);
                    sent++;
                    break;
                case TelegramSendResult.Rejected:
                    // Never sendable: marked as handled so it does not hold up the alerts after it.
                    await store.MarkSentAsync(alert.NotificationId, clock.UtcNow, cancellationToken);
                    break;
                case TelegramSendResult.Blocked:
                    // They blocked the bot: stop sending there. The alerts stay in the app.
                    await store.UnlinkChatAsync(alert.ChatId, cancellationToken);
                    break;
                default:
                    // Telegram is down or slowing us down: try the rest next round, in order.
                    return sent;
            }
        }

        return sent;
    }
}
