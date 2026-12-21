namespace CamCare.Application.Features.Alerts;

/// <summary>One alert for one person, written in their language when it happens.</summary>
public sealed record NewNotification(Guid UserId, string Kind, string Title, string? Body, Guid? BookingId, Guid? ConversationId, DateTimeOffset CreatedAt);

public sealed record NotificationRecord(Guid Id, string Kind, string Title, string? Body, Guid? BookingId, Guid? ConversationId, DateTimeOffset CreatedAt, DateTimeOffset? ReadAt);

/// <summary>An alert waiting to go to the person's linked Telegram chat.</summary>
public sealed record TelegramOutgoing(Guid NotificationId, long ChatId, string Title, string? Body);

/// <summary>The in-app inbox, and who has linked Telegram. Alerts are written after the change they describe is saved.</summary>
public interface INotificationStore
{
    Task AddAsync(NewNotification notification, CancellationToken cancellationToken);

    /// <summary>True when this person already has an alert of this kind for this booking (so a reminder goes out once).</summary>
    Task<bool> ExistsAsync(Guid userId, string kind, Guid bookingId, CancellationToken cancellationToken);

    /// <summary>True when this person has an unread message alert for this chat since <paramref name="since"/> (no alert per message).</summary>
    Task<bool> RecentUnreadMessageAsync(Guid userId, Guid conversationId, DateTimeOffset since, CancellationToken cancellationToken);

    Task<(IReadOnlyList<NotificationRecord> Items, int Total, int Unread)> ListAsync(Guid userId, int skip, int take, CancellationToken cancellationToken);

    /// <summary>Marks one alert read, or all of them when <paramref name="notificationId"/> is null.</summary>
    Task MarkReadAsync(Guid userId, Guid? notificationId, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>Alerts not yet sent to Telegram, made after <paramref name="since"/> and after the person linked Telegram.</summary>
    Task<IReadOnlyList<TelegramOutgoing>> ListForTelegramAsync(DateTimeOffset since, int limit, CancellationToken cancellationToken);

    Task MarkSentAsync(Guid notificationId, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>Saves the hash of a one-time code that links this person's Telegram (one open code per person).</summary>
    Task SaveLinkCodeAsync(Guid userId, string codeHash, DateTimeOffset expiresAt, CancellationToken cancellationToken);

    /// <summary>Uses a code: links the chat to the code's person and returns them, or null for an unknown, used or expired code.</summary>
    Task<Guid?> ConsumeLinkCodeAsync(string codeHash, long chatId, DateTimeOffset now, CancellationToken cancellationToken);

    Task<DateTimeOffset?> FindLinkAsync(Guid userId, CancellationToken cancellationToken);

    Task UnlinkUserAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Unlinks a chat (the person pressed Stop or blocked the bot). Returns the person it belonged to.</summary>
    Task<Guid?> UnlinkChatAsync(long chatId, CancellationToken cancellationToken);
}

/// <summary>Where an alert that could not be written is reported (the log). The action that caused it still succeeds.</summary>
public interface IAlertProblems
{
    void Report(string what, Exception exception);
}

/// <summary>One thing someone sent the bot.</summary>
public sealed record TelegramUpdate(long UpdateId, long ChatId, string? Text);

public enum TelegramSendResult
{
    Sent,

    /// <summary>The person blocked the bot or deleted the chat: stop sending to it.</summary>
    Blocked,

    /// <summary>Telegram refused this one message (for example too long): skip it, it stays in the app.</summary>
    Rejected,

    /// <summary>Telegram could not be reached, or asked us to slow down: try again later.</summary>
    Failed,
}

/// <summary>The Telegram Bot API (https://core.telegram.org/bots/api), with the bot's token.</summary>
public interface ITelegramApi
{
    Task<IReadOnlyList<TelegramUpdate>> GetUpdatesAsync(long offset, int timeoutSeconds, CancellationToken cancellationToken);

    Task<TelegramSendResult> SendAsync(long chatId, string text, CancellationToken cancellationToken);
}

/// <summary>The bot made with @BotFather. Telegram alerts are off until both are set.</summary>
public sealed record TelegramSettings(string? BotToken, string? BotUsername)
{
    public bool Enabled => !string.IsNullOrWhiteSpace(BotToken) && !string.IsNullOrWhiteSpace(BotUsername);
}
