using CamCare.Application.Abstractions;
using CamCare.Application.Common;
using CamCare.Application.Features.Marketplace;

namespace CamCare.Application.Features.Alerts;

public sealed record NotificationView(Guid Id, string Kind, string Title, string? Body, Guid? BookingId, Guid? ConversationId, DateTimeOffset CreatedAt, bool Read);

public sealed record NotificationPage(IReadOnlyList<NotificationView> Items, int Total, int Unread, int Page, int PageSize);

/// <summary>The bell: everything CamCare told this person, newest first.</summary>
public sealed class NotificationInboxHandler(ICurrentUser user, INotificationStore store, IClock clock)
{
    public const int MaxPageSize = 50;

    public async Task<Result<NotificationPage>> ListAsync(int page, int pageSize, CancellationToken cancellationToken)
    {
        if (Guard.SignedIn(user, out var userId) is { } denied)
        {
            return Guard.Fail<NotificationPage>(denied);
        }

        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);
        var (items, total, unread) = await store.ListAsync(userId, (page - 1) * pageSize, pageSize, cancellationToken);
        return Result.Ok(new NotificationPage(
            items.Select(n => new NotificationView(n.Id, n.Kind, n.Title, n.Body, n.BookingId, n.ConversationId, n.CreatedAt, n.ReadAt is not null)).ToList(),
            total,
            unread,
            page,
            pageSize));
    }

    /// <summary>Marks one alert read, or every alert when <paramref name="notificationId"/> is null.</summary>
    public async Task<Result<NotificationPage>> MarkReadAsync(Guid? notificationId, CancellationToken cancellationToken)
    {
        if (Guard.SignedIn(user, out var userId) is { } denied)
        {
            return Guard.Fail<NotificationPage>(denied);
        }

        await store.MarkReadAsync(userId, notificationId, clock.UtcNow, cancellationToken);
        return await ListAsync(1, MaxPageSize, cancellationToken);
    }
}
