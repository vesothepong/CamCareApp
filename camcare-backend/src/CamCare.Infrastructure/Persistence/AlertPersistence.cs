using Microsoft.EntityFrameworkCore;
using CamCare.Application.Features.Alerts;

namespace CamCare.Infrastructure.Persistence;

/// <summary>The inbox and the Telegram links, in SQL. Alerts are written right away, after the action they describe is saved.</summary>
internal sealed class NotificationStore(AppDbContext db) : INotificationStore
{
    public Task AddAsync(NewNotification n, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync($"""
            INSERT INTO notifications (user_id, kind, title, body, channel, booking_id, conversation_id, created_at)
            VALUES ({n.UserId}, {n.Kind}, {Clip(n.Title, 150)}, {n.Body}::text, 'in_app', {n.BookingId}::uuid, {n.ConversationId}::uuid, {n.CreatedAt.ToUniversalTime()})
            """, cancellationToken);

    public async Task<bool> ExistsAsync(Guid userId, string kind, Guid bookingId, CancellationToken cancellationToken) =>
        (await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS (SELECT 1 FROM notifications WHERE booking_id = {bookingId} AND kind = {kind} AND user_id = {userId}) AS "Value"
            """).ToListAsync(cancellationToken))[0];

    public async Task<bool> RecentUnreadMessageAsync(Guid userId, Guid conversationId, DateTimeOffset since, CancellationToken cancellationToken) =>
        (await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS (
              SELECT 1 FROM notifications
              WHERE user_id = {userId} AND conversation_id = {conversationId} AND kind = 'message'
                AND read_at IS NULL AND created_at >= {since.ToUniversalTime()}) AS "Value"
            """).ToListAsync(cancellationToken))[0];

    public async Task<(IReadOnlyList<NotificationRecord> Items, int Total, int Unread)> ListAsync(Guid userId, int skip, int take, CancellationToken cancellationToken)
    {
        var items = await db.Database.SqlQuery<NotificationRecord>($"""
            SELECT id AS "Id", kind AS "Kind", title AS "Title", body AS "Body", booking_id AS "BookingId",
                   conversation_id AS "ConversationId", created_at AS "CreatedAt", read_at AS "ReadAt"
            FROM notifications
            WHERE user_id = {userId} AND channel = 'in_app'
            ORDER BY created_at DESC, id
            OFFSET {skip} LIMIT {take}
            """).ToListAsync(cancellationToken);
        var counts = await db.Database.SqlQuery<CountRow>($"""
            SELECT count(*)::int AS "Total", (count(*) FILTER (WHERE read_at IS NULL))::int AS "Unread"
            FROM notifications WHERE user_id = {userId} AND channel = 'in_app'
            """).ToListAsync(cancellationToken);
        return (items, counts[0].Total, counts[0].Unread);
    }

    public Task MarkReadAsync(Guid userId, Guid? notificationId, DateTimeOffset now, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync($"""
            UPDATE notifications SET read_at = {now.ToUniversalTime()}
            WHERE user_id = {userId} AND read_at IS NULL AND ({notificationId}::uuid IS NULL OR id = {notificationId}::uuid)
            """, cancellationToken);

    public async Task<IReadOnlyList<TelegramOutgoing>> ListForTelegramAsync(DateTimeOffset since, int limit, CancellationToken cancellationToken) =>
        await db.Database.SqlQuery<TelegramOutgoing>($"""
            SELECT n.id AS "NotificationId", t.chat_id AS "ChatId", n.title AS "Title", n.body AS "Body"
            FROM notifications n
            JOIN telegram_links t ON t.user_id = n.user_id
            WHERE n.sent_at IS NULL AND n.read_at IS NULL AND n.channel = 'in_app'
              AND n.created_at >= {since.ToUniversalTime()} AND n.created_at >= t.linked_at
            ORDER BY n.created_at, n.id
            LIMIT {limit}
            """).ToListAsync(cancellationToken);

    public Task MarkSentAsync(Guid notificationId, DateTimeOffset now, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync($"UPDATE notifications SET sent_at = {now.ToUniversalTime()} WHERE id = {notificationId}", cancellationToken);

    public async Task SaveLinkCodeAsync(Guid userId, string codeHash, DateTimeOffset expiresAt, CancellationToken cancellationToken)
    {
        // A new link replaces any earlier one that was not used.
        await db.Database.ExecuteSqlAsync($"DELETE FROM telegram_link_codes WHERE user_id = {userId}", cancellationToken);
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO telegram_link_codes (code_hash, user_id, expires_at) VALUES ({codeHash}, {userId}, {expiresAt.ToUniversalTime()})
            """, cancellationToken);
    }

    public async Task<Guid?> ConsumeLinkCodeAsync(string codeHash, long chatId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var at = now.ToUniversalTime();

        // Marking the code used and reading its owner is one statement, so a code cannot be used twice, even at once.
        var owners = await db.Database.SqlQuery<Guid>($"""
            UPDATE telegram_link_codes SET used_at = {at}
            WHERE code_hash = {codeHash} AND used_at IS NULL AND expires_at > {at}
            RETURNING user_id AS "Value"
            """).ToListAsync(cancellationToken);
        if (owners.Count == 0)
        {
            return null;
        }

        // One chat, one person: a chat linked to someone else moves to this person.
        var userId = owners[0];
        await db.Database.ExecuteSqlAsync($"DELETE FROM telegram_links WHERE chat_id = {chatId} AND user_id <> {userId}", cancellationToken);
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO telegram_links (user_id, chat_id, linked_at) VALUES ({userId}, {chatId}, {at})
            ON CONFLICT (user_id) DO UPDATE SET chat_id = EXCLUDED.chat_id, linked_at = EXCLUDED.linked_at
            """, cancellationToken);
        return userId;
    }

    public async Task<DateTimeOffset?> FindLinkAsync(Guid userId, CancellationToken cancellationToken)
    {
        var rows = await db.Database.SqlQuery<DateTimeOffset>($"""SELECT linked_at AS "Value" FROM telegram_links WHERE user_id = {userId}""")
            .ToListAsync(cancellationToken);
        return rows.Count == 0 ? null : rows[0];
    }

    public Task UnlinkUserAsync(Guid userId, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync($"DELETE FROM telegram_links WHERE user_id = {userId}", cancellationToken);

    public async Task<Guid?> UnlinkChatAsync(long chatId, CancellationToken cancellationToken)
    {
        var rows = await db.Database.SqlQuery<Guid>($"""DELETE FROM telegram_links WHERE chat_id = {chatId} RETURNING user_id AS "Value" """)
            .ToListAsync(cancellationToken);
        return rows.Count == 0 ? null : rows[0];
    }

    private static string Clip(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";

    private sealed record CountRow(int Total, int Unread);
}
