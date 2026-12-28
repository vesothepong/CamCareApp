using CamCare.Application.Abstractions;
using CamCare.Application.Common;
using CamCare.Application.Features.Alerts;
using CamCare.Application.Features.Marketplace;
using CamCare.Domain;
using CamCare.Domain.Auth;
using CamCare.Domain.Bookings;
using CamCare.Domain.Messaging;
using CamCare.Domain.Quotations;

namespace CamCare.Application.Features.Chat;

public sealed record ConversationView(Guid Id, Guid? BookingId, Guid CustomerId, Guid ProviderId, bool CanWrite, DateTimeOffset CreatedAt);

/// <summary>
/// A message as the apps see it. For a photo, <see cref="PhotoUrl"/> is a private link that expires after 15 minutes
/// (ask for the messages again for a fresh one). For a quotation card or a decision note, <see cref="Quotation"/> holds
/// the version as it is now, so an old card shows "accepted" once the customer accepted it.
/// </summary>
public sealed record MessageView(Guid Id, Guid ConversationId, Guid SenderId, MessageKind Kind, string? Body, string? PhotoUrl, QuotationCard? Quotation, DateTimeOffset SentAt, DateTimeOffset? ReadAt)
{
    /// <summary>The booking of a price request's card, and of the photos sent with it.</summary>
    public Guid? BookingId { get; init; }

    /// <summary>Set on the card of a price request.</summary>
    public RequestCard? Request { get; init; }

    /// <summary>Set on the card of extra work, as it is now.</summary>
    public Bookings.ExtraWorkView? Extra { get; init; }
}

/// <summary>A price request as it is now. The address is never here: only the district, and how far it is.</summary>
public sealed record RequestCard(
    Guid BookingId,
    string BookingCode,
    BookingStatus Status,
    string? ServiceTitle,
    string? ServiceTitleKm,
    string? Problem,
    string District,
    int? DistanceKm,
    DateTimeOffset? Start,
    DateTimeOffset? End,
    DateTimeOffset? RespondBy)
{
    /// <summary>How many providers got the same request. Who the others are, and their prices, stay private.</summary>
    public int AskedProviders { get; init; } = 1;

    /// <summary>Closed by itself, because the customer paid another provider they had asked.</summary>
    public bool ChoseAnother { get; init; }
}

public sealed record QuotationCard(Guid VersionId, Guid? BookingId, int VersionNo, decimal Total, string Currency, QuotationStatus Status, DateTimeOffset ValidUntil)
{
    public IReadOnlyList<QuotationLineView> Lines { get; init; } = [];

    public string? Note { get; init; }

    /// <summary>When the provider will do the job for this price.</summary>
    public DateTimeOffset? JobStart { get; init; }

    public DateTimeOffset? JobEnd { get; init; }

    /// <summary>Where the booking stands: an accepted price still has to be paid.</summary>
    public BookingStatus? BookingStatus { get; init; }

    /// <summary>Set when this price waits for an answer and is for another time: the time the customer knows.</summary>
    public DateTimeOffset? PreviousStart { get; init; }

    /// <summary>With <see cref="PreviousStart"/>: only the time changed, the total is the same as before.</summary>
    public bool SamePrice { get; init; }
}

public sealed record ReadReceipt(Guid ConversationId, Guid ReaderId, IReadOnlyList<Guid> MessageIds, DateTimeOffset ReadAt);

public sealed record ConversationPage(IReadOnlyList<ConversationSummary> Items, int Total, int Page, int PageSize);

/// <summary>
/// Chat between a customer and a provider (BR-10): one chat per pair, for questions and for every booking.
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
    MessageViewBuilder views,
    IUnitOfWork unitOfWork,
    IAlerts alerts,
    IClock clock)
{
    public const int MaxPageSize = 50;
    public const int MaxMessages = 100;
    public const int MaxRequestPhotos = 3;

    /// <summary>The chat with the other person of a booking, created the first time either side opens it.</summary>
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

        return await OpenAsync(booking.CustomerId, booking.ProviderId, bookingId, cancellationToken);
    }

    /// <summary>A customer asks a verified provider something before booking. It is the same chat their bookings use.</summary>
    public async Task<Result<ConversationView>> OpenEnquiryAsync(Guid providerId, CancellationToken cancellationToken)
    {
        if (user.UserId is not { } customerId || !user.IsInRole(Roles.Customer))
        {
            return Result.Fail<ConversationView>(ErrorKind.Forbidden, "chat.customer_only", "Only customers can start an enquiry.");
        }

        if (!await directory.IsListedAsync(providerId, cancellationToken))
        {
            return Guard.NotFound<ConversationView>("provider");
        }

        if (providerId == customerId)
        {
            return Result.Fail<ConversationView>(ErrorKind.Validation, "chat.self", "You cannot start a chat with yourself.");
        }

        return await OpenAsync(customerId, providerId, null, cancellationToken);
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
        return Result.Ok(await views.BuildAsync(messages, cancellationToken));
    }

    public async Task<Result<MessageView>> SendAsync(Guid conversationId, string body, CancellationToken cancellationToken)
    {
        var (failure, conversation, userId) = await LoadAsync(conversationId, cancellationToken);
        if (failure is not null)
        {
            return Guard.Fail<MessageView>(failure);
        }

        var standing = await chats.GetStandingAsync(conversation!.CustomerId, conversation.ProviderId, cancellationToken);
        if (!standing.CanWrite)
        {
            return Result.Fail<MessageView>(ErrorKind.Conflict, "chat.closed", "This chat is closed. You can still read it.");
        }

        var message = conversation.Write(userId, body, clock.UtcNow);
        await chats.AddMessageAsync(message, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        var view = (await views.BuildAsync([message], cancellationToken))[0];
        await notifier.MessageSentAsync([conversation.CustomerId, conversation.ProviderId], view, cancellationToken);
        await alerts.MessageAsync(conversation.OtherParty(userId), userId, conversation.Id, standing.LatestBookingId, cancellationToken);
        return Result.Ok(view);
    }

    /// <summary>
    /// Sends a photo. It is checked (a real JPEG or PNG, at most 5 MB), cleaned of its location and other metadata,
    /// stored privately, then posted as a message. If saving the message fails, the stored file is removed again.
    /// </summary>
    public Task<Result<MessageView>> SendPhotoAsync(Guid conversationId, byte[] content, string? caption, CancellationToken cancellationToken) =>
        PostPhotoAsync(conversationId, content, caption, null, cancellationToken);

    /// <summary>A photo of the problem, sent with a price request. It appears in the chat and on the booking.</summary>
    public async Task<Result<MessageView>> AddRequestPhotoAsync(Guid bookingId, byte[] content, CancellationToken cancellationToken)
    {
        if (Guard.SignedIn(user, out var userId) is { } denied)
        {
            return Guard.Fail<MessageView>(denied);
        }

        var booking = await bookings.FindAsync(bookingId, cancellationToken);
        if (booking is null || booking.CustomerId != userId)
        {
            return Guard.NotFound<MessageView>("booking");
        }

        if (booking.BookingType != BookingType.QuoteBased || booking.Status is not (BookingStatus.Requested or BookingStatus.Quoted))
        {
            return Result.Fail<MessageView>(ErrorKind.Validation, "booking.photo_closed", "Photos can be added only while you wait for a price. Send it in the chat instead.");
        }

        if ((await chats.ListBookingPhotosAsync(bookingId, cancellationToken)).Count >= MaxRequestPhotos)
        {
            return Result.Fail<MessageView>(ErrorKind.Validation, "booking.photo_limit", $"You can add up to {MaxRequestPhotos} photos. Send more in the chat.");
        }

        var posted = await PostRequestPhotoAsync(booking, content, cancellationToken);
        if (posted.IsSuccess && booking.RequestGroupId is { } groupId)
        {
            // The customer adds a photo once; every provider they asked gets it in their own chat.
            foreach (var other in (await bookings.ListGroupAsync(groupId, cancellationToken)).Where(b => b.Id != bookingId && b.Status is (BookingStatus.Requested or BookingStatus.Quoted)))
            {
                await PostRequestPhotoAsync(other, content, cancellationToken);
            }
        }

        return posted;
    }

    private async Task<Result<MessageView>> PostRequestPhotoAsync(Booking booking, byte[] content, CancellationToken cancellationToken)
    {
        var conversation = await chats.FindBetweenAsync(booking.CustomerId, booking.ProviderId, cancellationToken);
        return conversation is null
            ? Guard.NotFound<MessageView>("conversation")
            : await PostPhotoAsync(conversation.Id, content, null, booking.Id, cancellationToken);
    }

    private async Task<Result<MessageView>> PostPhotoAsync(Guid conversationId, byte[] content, string? caption, Guid? bookingId, CancellationToken cancellationToken)
    {
        var (failure, conversation, userId) = await LoadAsync(conversationId, cancellationToken);
        if (failure is not null)
        {
            return Guard.Fail<MessageView>(failure);
        }

        var standing = await chats.GetStandingAsync(conversation!.CustomerId, conversation.ProviderId, cancellationToken);
        if (!standing.CanWrite)
        {
            return Result.Fail<MessageView>(ErrorKind.Conflict, "chat.closed", "This chat is closed. You can still read it.");
        }

        var photo = PhotoCleaner.Clean(content);
        var now = clock.UtcNow;
        var attachment = Attachment.ChatPhoto(userId, conversation.Id, photo.MimeType, photo.Bytes.Length, now);
        var message = conversation.WritePhoto(userId, attachment, caption, now, bookingId);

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
            storage.GetReadUrl(attachment.FileKey, MessageViewBuilder.PhotoLinkLifetime).ToString(), null, message.SentAt, message.ReadAt) { BookingId = bookingId };
        await notifier.MessageSentAsync([conversation.CustomerId, conversation.ProviderId], view, cancellationToken);
        if (bookingId is null)
        {
            // A request's photo comes with the "new request" alert already.
            await alerts.MessageAsync(conversation.OtherParty(userId), userId, conversation.Id, standing.LatestBookingId, cancellationToken);
        }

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

    private async Task<Result<ConversationView>> OpenAsync(Guid customerId, Guid providerId, Guid? bookingId, CancellationToken cancellationToken)
    {
        var conversation = await chats.FindBetweenAsync(customerId, providerId, cancellationToken);
        if (conversation is null)
        {
            conversation = Conversation.Between(customerId, providerId, clock.UtcNow);
            if (!await TryCreateAsync(conversation, cancellationToken))
            {
                // The other side opened it at the same moment: use theirs.
                conversation = await chats.FindBetweenAsync(customerId, providerId, cancellationToken);
            }
        }

        if (conversation is null)
        {
            return Result.Fail<ConversationView>(ErrorKind.Conflict, "chat.busy", "Try again.");
        }

        var standing = await chats.GetStandingAsync(customerId, providerId, cancellationToken);
        return Result.Ok(new ConversationView(
            conversation.Id, bookingId ?? standing.LatestBookingId, customerId, providerId, standing.CanWrite, conversation.CreatedAt));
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
}
