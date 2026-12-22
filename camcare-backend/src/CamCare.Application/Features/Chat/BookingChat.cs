using CamCare.Application.Abstractions;
using CamCare.Domain.Bookings;
using CamCare.Domain.Messaging;
using CamCare.Domain.Quotations;

namespace CamCare.Application.Features.Chat;

/// <summary>Turns stored messages into what the apps see: fresh photo links and quotation cards with their current status.</summary>
public sealed class MessageViewBuilder(IAttachmentRepository attachments, IFileStorage storage, IQuotationRepository quotations)
{
    public static readonly TimeSpan PhotoLinkLifetime = TimeSpan.FromMinutes(15);

    public async Task<IReadOnlyList<MessageView>> BuildAsync(IReadOnlyList<Message> messages, CancellationToken cancellationToken)
    {
        var attachmentIds = messages.Where(m => m.AttachmentId is not null).Select(m => m.AttachmentId!.Value).Distinct().ToList();
        var keys = attachmentIds.Count == 0
            ? new Dictionary<Guid, string>()
            : (await attachments.FindManyAsync(attachmentIds, cancellationToken)).ToDictionary(a => a.Id, a => a.FileKey);

        var versionIds = messages.Where(m => m.QuotationVersionId is not null).Select(m => m.QuotationVersionId!.Value).Distinct().ToList();
        var versions = versionIds.Count == 0
            ? new Dictionary<Guid, QuotationVersion>()
            : (await quotations.FindVersionsAsync(versionIds, cancellationToken)).ToDictionary(v => v.Id);

        var bookings = versionIds.Count == 0
            ? new Dictionary<Guid, Guid>()
            : await quotations.FindVersionBookingsAsync(versionIds, cancellationToken);

        return messages.Select(m => new MessageView(
            m.Id, m.ConversationId, m.SenderId, m.Kind, m.Body,
            m.AttachmentId is { } a && keys.TryGetValue(a, out var key) ? storage.GetReadUrl(key, PhotoLinkLifetime).ToString() : null,
            m.QuotationVersionId is { } v && versions.TryGetValue(v, out var version)
                ? new QuotationCard(version.Id, bookings.TryGetValue(version.Id, out var booking) ? booking : null, version.VersionNo, version.TotalAmount, version.Currency, version.Status, version.ValidUntil)
                : null,
            m.SentAt, m.ReadAt)).ToList();
    }
}

/// <summary>
/// Posts quotation cards and decision notes into the chat of a booking's two people, as part of the same save as the quotation itself,
/// so a quotation and its card are stored together or not at all. After the save, <see cref="PublishAsync"/> pushes them live.
/// </summary>
public sealed class BookingChatPoster(IChatRepository chats, IChatNotifier notifier, MessageViewBuilder views)
{
    private readonly List<(Conversation Conversation, Message Message)> _staged = [];

    public async Task CardAsync(Booking booking, QuotationVersion version, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var conversation = await ConversationAsync(booking, now, cancellationToken);
        Stage(conversation, conversation.WriteQuotationCard(booking.ProviderId, version.Id, version.VersionNo, version.TotalAmount, version.Currency, now));
        await chats.AddMessageAsync(_staged[^1].Message, cancellationToken);
    }

    public async Task NoteAsync(Booking booking, Guid actorId, string text, Guid? versionId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var conversation = await ConversationAsync(booking, now, cancellationToken);
        Stage(conversation, conversation.WriteNote(actorId, text, versionId, now));
        await chats.AddMessageAsync(_staged[^1].Message, cancellationToken);
    }

    /// <summary>Pushes the posted messages to both people's open apps. Call after the save succeeded.</summary>
    public async Task PublishAsync(CancellationToken cancellationToken)
    {
        if (_staged.Count == 0)
        {
            return;
        }

        var built = await views.BuildAsync(_staged.Select(s => s.Message).ToList(), cancellationToken);
        for (var i = 0; i < built.Count; i++)
        {
            var c = _staged[i].Conversation;
            await notifier.MessageSentAsync([c.CustomerId, c.ProviderId], built[i], cancellationToken);
        }

        _staged.Clear();
    }

    private void Stage(Conversation conversation, Message message) => _staged.Add((conversation, message));

    private async Task<Conversation> ConversationAsync(Booking booking, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (_staged.FirstOrDefault(s => s.Conversation.CustomerId == booking.CustomerId && s.Conversation.ProviderId == booking.ProviderId).Conversation is { } staged)
        {
            return staged;
        }

        var conversation = await chats.FindBetweenAsync(booking.CustomerId, booking.ProviderId, cancellationToken);
        if (conversation is null)
        {
            conversation = Conversation.Between(booking.CustomerId, booking.ProviderId, now);
            await chats.AddAsync(conversation, cancellationToken);
        }

        return conversation;
    }
}
