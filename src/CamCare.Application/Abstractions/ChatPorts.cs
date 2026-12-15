using CamCare.Domain.Messaging;

namespace CamCare.Application.Abstractions;

/// <summary>One line of a user's chat list: who the chat is with, the last message and how many are unread.</summary>
public sealed record ConversationSummary(
    Guid Id,
    Guid? BookingId,
    string? BookingCode,
    Guid CustomerId,
    Guid ProviderId,
    string OtherPartyName,
    string? LastMessage,
    DateTimeOffset? LastMessageAt,
    int Unread,
    DateTimeOffset CreatedAt);

public interface IChatRepository
{
    Task<Conversation?> FindAsync(Guid id, CancellationToken cancellationToken);

    Task<Conversation?> FindForBookingAsync(Guid bookingId, CancellationToken cancellationToken);

    Task<Conversation?> FindEnquiryAsync(Guid customerId, Guid providerId, CancellationToken cancellationToken);

    Task AddAsync(Conversation conversation, CancellationToken cancellationToken);

    Task AddMessageAsync(Message message, CancellationToken cancellationToken);

    /// <summary>Messages before a time (or the newest), newest first.</summary>
    Task<IReadOnlyList<Message>> ListMessagesAsync(Guid conversationId, DateTimeOffset? before, int limit, CancellationToken cancellationToken);

    /// <summary>Messages the reader has not read yet: sent by the other party, with no read time.</summary>
    Task<IReadOnlyList<Message>> ListUnreadAsync(Guid conversationId, Guid readerId, CancellationToken cancellationToken);

    /// <summary>The user's chats, most recent activity first.</summary>
    Task<(IReadOnlyList<ConversationSummary> Items, int Total)> ListSummariesAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken);
}

/// <summary>Pushes chat events to the users' open apps (SignalR). Sending never fails because a user is offline.</summary>
public interface IChatNotifier
{
    Task MessageSentAsync(IReadOnlyCollection<Guid> userIds, object message, CancellationToken cancellationToken);

    Task MessagesReadAsync(Guid userId, object receipt, CancellationToken cancellationToken);
}
