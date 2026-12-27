using CamCare.Domain.Common;

namespace CamCare.Domain.Messaging;

/// <summary>One message in a conversation. Messages are never edited; the receiver marks them read.</summary>
public sealed class Message : Entity
{
    private Message()
    {
    }

    public Guid ConversationId { get; private set; }
    public Guid SenderId { get; private set; }
    public MessageKind Kind { get; private set; }
    public string? Body { get; private set; }
    public Guid? AttachmentId { get; private set; }

    /// <summary>For a quotation card (and the note after a decision): the quotation version it is about.</summary>
    public Guid? QuotationVersionId { get; private set; }

    /// <summary>For the card of a price request, and the photos sent with it: the booking they belong to.</summary>
    public Guid? BookingId { get; private set; }

    /// <summary>For the card of extra work the provider asked for during a job.</summary>
    public Guid? ExtraWorkId { get; private set; }
    public DateTimeOffset SentAt { get; private set; }
    public DateTimeOffset? ReadAt { get; private set; }

    internal static Message Create(Guid conversationId, Guid senderId, MessageKind kind, string? body, DateTimeOffset now, Guid? attachmentId = null, Guid? quotationVersionId = null, Guid? bookingId = null, Guid? extraWorkId = null) => new()
    {
        ConversationId = conversationId,
        SenderId = senderId,
        Kind = kind,
        Body = body,
        AttachmentId = attachmentId,
        QuotationVersionId = quotationVersionId,
        BookingId = bookingId,
        ExtraWorkId = extraWorkId,
        SentAt = now,
    };

    /// <summary>Marks the message read by its receiver. The sender's own messages and already-read ones are left alone.</summary>
    public bool MarkReadBy(Guid readerId, DateTimeOffset now)
    {
        if (readerId == SenderId || ReadAt is not null)
        {
            return false;
        }

        ReadAt = now;
        return true;
    }
}
