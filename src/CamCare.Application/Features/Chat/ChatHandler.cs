using CamCare.Application.Abstractions;
using CamCare.Application.Common;
using CamCare.Application.Features.Marketplace;
using CamCare.Domain;
using CamCare.Domain.Auth;
using CamCare.Domain.Messaging;

namespace CamCare.Application.Features.Chat;

public sealed record ConversationView(Guid Id, Guid? BookingId, Guid CustomerId, Guid ProviderId, bool CanWrite, DateTimeOffset CreatedAt);

/// <summary>A message as the apps see it. For a photo, <see cref="PhotoUrl"/> is a private link that expires after 15 minutes; ask for the messages again for a fresh one.</summary>
public sealed record MessageView(Guid Id, Guid ConversationId, Guid SenderId, MessageKind Kind, string? Body, string? PhotoUrl, DateTimeOffset SentAt, DateTimeOffset? ReadAt);

public sealed record ReadReceipt(Guid ConversationId, Guid ReaderId, IReadOnlyList<Guid> MessageIds, DateTimeOffset ReadAt);

public sealed record ConversationPage(IReadOnlyList<ConversationSummary> Items, int Total, int Page, int PageSize);

/// <summary>
/// Chat between a customer and a provider (BR-10): a chat per booking, and enquiries before booking.
/// Messages are saved first, then pushed live to both people's open apps; a closed app catches up by reading the list.
/// </summary>
public sealed class ChatHandler(
    ICurrentUser user,
    IChatRepository chats,
    IBookingRepository bookings,
    IProviderDirectory directory,
    IChatNotifier notifier,
    IAttachmentRepository attachments,
    IFileStorage storage,
    IUnitOfWork unitOfWork,
    IClock clock)
{
    public static readonly TimeSpan PhotoLinkLifetime = TimeSpan.FromMinutes(15);

    public const int MaxPageSize = 50;
    public const int MaxMessages = 100;

    /// <summary>The chat of a booking, created the first time either side opens it.</summary>
    public async Task<Result<ConversationView>> OpenForBookingAsync(Guid bookingId, CancellationToken cancellationToken)
    {
        if (Guard.SignedIn(user, out var userId) is { } denied)
        {
            return Guard.Fail<ConversationView>(denied);
        }

        var booking = await bookings.FindAsync(bookingId, cancellationToken);
        if (booking is null || !booking.IsParticipant(userId))
        {
            return Guard.NotFound<ConversationView>("booking");
        }

        var conversation = await chats.FindForBookingAsync(bookingId, cancellationToken);
        if (conversation is null)
        {
            conversation = Conversation.ForBooking(booking, clock.UtcNow);
            if (!await TryCreateAsync(conversation, cancellationToken))
            {
                // The other side opened it at the same moment: use theirs.
                conversation = await chats.FindForBookingAsync(bookingId, cancellationToken);
            }
        }

        return conversation is null
            ? Result.Fail<ConversationView>(ErrorKind.Conflict, "chat.busy", "Try again.")
            : Result.Ok(View(conversation, Conversation.BookingAllowsChat(booking.Status)));
    }

    /// <summary>A customer asks a verified provider something before booking. One enquiry chat per pair.</summary>
    public async Task<Result<ConversationView>> OpenEnquiryAsync(Guid providerId, CancellationToken cancellationToken)
    {
        if (user.UserId is not { } customerId || !user.IsInRole(Roles.Customer))
        {
            return Result.Fail<ConversationView>(ErrorKind.Forbidden, "chat.customer_only", "Only customers can start an enquiry.");
        }

        if (await directory.GetStatusAsync(providerId, cancellationToken) != ProviderStatus.Verified)
        {
            return Guard.NotFound<ConversationView>("provider");
        }

        if (providerId == customerId)
        {
            return Result.Fail<ConversationView>(ErrorKind.Validation, "chat.self", "You cannot start a chat with yourself.");
        }

        var conversation = await chats.FindEnquiryAsync(customerId, providerId, cancellationToken);
        if (conversation is null)
        {
            conversation = Conversation.Enquiry(customerId, providerId, clock.UtcNow);
            if (!await TryCreateAsync(conversation, cancellationToken))
            {
                conversation = await chats.FindEnquiryAsync(customerId, providerId, cancellationToken);
            }
        }

        return conversation is null
            ? Result.Fail<ConversationView>(ErrorKind.Conflict, "chat.busy", "Try again.")
            : Result.Ok(View(conversation, canWrite: true));
    }

    public async Task<Result<ConversationPage>> ListAsync(int page, int pageSize, CancellationToken cancellationToken)
    {
        if (Guard.SignedIn(user, out var userId) is { } denied)
        {
            return Guard.Fail<ConversationPage>(denied);
        }

        if (page < 1 || pageSize is < 1 or > MaxPageSize)
        {
            return Result.Fail<ConversationPage>(ErrorKind.Validation, "list.paging", $"Use a page of 1 or more and a page size from 1 to {MaxPageSize}.");
        }

        var (items, total) = await chats.ListSummariesAsync(userId, page, pageSize, cancellationToken);
        return Result.Ok(new ConversationPage(items, total, page, pageSize));
    }

    /// <summary>Messages newest first. For older ones, pass the sent time of the oldest message you have as 'before'.</summary>
    public async Task<Result<IReadOnlyList<MessageView>>> GetMessagesAsync(Guid conversationId, DateTimeOffset? before, int limit, CancellationToken cancellationToken)
    {
        var (failure, _, _) = await LoadAsync(conversationId, cancellationToken);
        if (failure is not null)
        {
            return Guard.Fail<IReadOnlyList<MessageView>>(failure);
        }

        if (limit is < 1 or > MaxMessages)
        {
            return Result.Fail<IReadOnlyList<MessageView>>(ErrorKind.Validation, "list.paging", $"Ask for 1 to {MaxMessages} messages.");
        }

        var messages = await chats.ListMessagesAsync(conversationId, before?.ToUniversalTime(), limit, cancellationToken);
        return Result.Ok(await ViewsAsync(messages, cancellationToken));
    }

    public async Task<Result<MessageView>> SendAsync(Guid conversationId, string body, CancellationToken cancellationToken)
    {
        var (failure, conversation, userId) = await LoadAsync(conversationId, cancellationToken);
        if (failure is not null)
        {
            return Guard.Fail<MessageView>(failure);
        }

        if (await ChatClosedAsync(conversation!, cancellationToken))
        {
            return Result.Fail<MessageView>(ErrorKind.Conflict, "chat.closed", "This booking has ended, so its chat is read-only.");
        }

        var message = conversation!.Write(userId, body, clock.UtcNow);
        await chats.AddMessageAsync(message, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        var view = (await ViewsAsync([message], cancellationToken))[0];
        await notifier.MessageSentAsync([conversation.CustomerId, conversation.ProviderId], view, cancellationToken);
        return Result.Ok(view);
    }

    /// <summary>
    /// Sends a photo. It is checked (a real JPEG or PNG, at most 5 MB), cleaned of its location and other metadata,
    /// stored privately, then posted as a message. If saving the message fails, the stored file is removed again.
    /// </summary>
    public async Task<Result<MessageView>> SendPhotoAsync(Guid conversationId, byte[] content, string? caption, CancellationToken cancellationToken)
    {
        var (failure, conversation, userId) = await LoadAsync(conversationId, cancellationToken);
        if (failure is not null)
        {
            return Guard.Fail<MessageView>(failure);
        }

        if (await ChatClosedAsync(conversation!, cancellationToken))
        {
            return Result.Fail<MessageView>(ErrorKind.Conflict, "chat.closed", "This booking has ended, so its chat is read-only.");
        }

        var photo = PhotoCleaner.Clean(content);
        var now = clock.UtcNow;
        var attachment = Attachment.ChatPhoto(userId, conversation!.Id, photo.MimeType, photo.Bytes.Length, now);
        var message = conversation.WritePhoto(userId, attachment, caption, now);

        try
        {
            await storage.PutAsync(attachment.FileKey, photo.Bytes, photo.MimeType, cancellationToken);
        }
        catch (StorageFullException ex)
        {
            return Result.Fail<MessageView>(ErrorKind.Conflict, "storage.full", ex.Message);
        }

        try
        {
            await attachments.AddAsync(attachment, cancellationToken);
            await chats.AddMessageAsync(message, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            await storage.DeleteAsync(attachment.FileKey, CancellationToken.None);
            throw;
        }

        var view = new MessageView(message.Id, message.ConversationId, message.SenderId, message.Kind, message.Body,
            storage.GetReadUrl(attachment.FileKey, PhotoLinkLifetime).ToString(), message.SentAt, message.ReadAt);
        await notifier.MessageSentAsync([conversation.CustomerId, conversation.ProviderId], view, cancellationToken);
        return Result.Ok(view);
    }

    /// <summary>Marks everything the other side sent as read, and tells the other side's apps (read receipts).</summary>
    public async Task<Result<ReadReceipt>> MarkReadAsync(Guid conversationId, CancellationToken cancellationToken)
    {
        var (failure, conversation, userId) = await LoadAsync(conversationId, cancellationToken);
        if (failure is not null)
        {
            return Guard.Fail<ReadReceipt>(failure);
        }

        var now = clock.UtcNow;
        var unread = await chats.ListUnreadAsync(conversationId, userId, cancellationToken);
        var marked = unread.Where(m => m.MarkReadBy(userId, now)).Select(m => m.Id).ToList();
        var receipt = new ReadReceipt(conversationId, userId, marked, now);
        if (marked.Count > 0)
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
            await notifier.MessagesReadAsync(conversation!.OtherParty(userId), receipt, cancellationToken);
        }

        return Result.Ok(receipt);
    }

    private async Task<(Failure? Failure, Conversation? Conversation, Guid UserId)> LoadAsync(Guid conversationId, CancellationToken cancellationToken)
    {
        if (Guard.SignedIn(user, out var userId) is { } denied)
        {
            return (denied, null, Guid.Empty);
        }

        var conversation = await chats.FindAsync(conversationId, cancellationToken);

        // Someone outside the chat gets the same answer as for a chat that does not exist.
        return conversation is null || !conversation.IsParticipant(userId)
            ? (new Failure(ErrorKind.NotFound, "conversation.not_found", "That chat does not exist."), null, userId)
            : (null, conversation, userId);
    }

    private async Task<bool> ChatClosedAsync(Conversation conversation, CancellationToken cancellationToken) =>
        conversation.BookingId is { } bookingId
        && await bookings.FindAsync(bookingId, cancellationToken) is { } booking
        && !Conversation.BookingAllowsChat(booking.Status);

    /// <summary>Views of messages; photo messages get a fresh private link.</summary>
    private async Task<IReadOnlyList<MessageView>> ViewsAsync(IReadOnlyList<Message> messages, CancellationToken cancellationToken)
    {
        var ids = messages.Where(m => m.AttachmentId is not null).Select(m => m.AttachmentId!.Value).Distinct().ToList();
        var keys = ids.Count == 0
            ? new Dictionary<Guid, string>()
            : (await attachments.FindManyAsync(ids, cancellationToken)).ToDictionary(a => a.Id, a => a.FileKey);

        return messages.Select(m => new MessageView(
            m.Id, m.ConversationId, m.SenderId, m.Kind, m.Body,
            m.AttachmentId is { } a && keys.TryGetValue(a, out var key) ? storage.GetReadUrl(key, PhotoLinkLifetime).ToString() : null,
            m.SentAt, m.ReadAt)).ToList();
    }

    private async Task<bool> TryCreateAsync(Conversation conversation, CancellationToken cancellationToken)
    {
        try
        {
            await chats.AddAsync(conversation, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DataConflictException)
        {
            return false;
        }
    }

    private static ConversationView View(Conversation c, bool canWrite) => new(c.Id, c.BookingId, c.CustomerId, c.ProviderId, canWrite, c.CreatedAt);
}
