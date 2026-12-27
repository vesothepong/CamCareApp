using CamCare.Domain.Bookings;
using CamCare.Domain.Common;

namespace CamCare.Domain.Messaging;

/// <summary>
/// The chat between one customer and one provider. There is one per pair: questions before booking and every booking
/// they have together share it, so the history is always there. Only these two people can read or write in it (BR-10).
/// </summary>
public sealed class Conversation : Entity
{
    public const int MaxMessageLength = 2000;

    private Conversation()
    {
    }

    public Guid CustomerId { get; private set; }
    public Guid ProviderId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    public static Conversation Between(Guid customerId, Guid providerId, DateTimeOffset now)
    {
        if (customerId == providerId)
        {
            throw new DomainException("chat.self", "You cannot start a chat with yourself.");
        }

        return new Conversation { CustomerId = customerId, ProviderId = providerId, CreatedAt = now };
    }

    public bool IsParticipant(Guid userId) => userId == CustomerId || userId == ProviderId;

    public Guid OtherParty(Guid userId) => userId == CustomerId ? ProviderId : CustomerId;

    /// <summary>Writes a text message. The caller checks that the chat is still open.</summary>
    public Message Write(Guid senderId, string body, DateTimeOffset now)
    {
        if (!IsParticipant(senderId))
        {
            throw new DomainException("chat.not_participant", "Only the customer and the provider can write in this chat.");
        }

        var text = (body ?? string.Empty).Trim();
        if (text.Length == 0 || text.Length > MaxMessageLength)
        {
            throw new DomainException("chat.body", $"Write a message of 1 to {MaxMessageLength} characters.");
        }

        return Message.Create(Id, senderId, MessageKind.Text, text, now);
    }

    public const int MaxCaptionLength = 500;

    /// <summary>Sends a photo, with an optional caption. The photo was checked and cleaned before it was stored.</summary>
    public Message WritePhoto(Guid senderId, Attachment photo, string? caption, DateTimeOffset now, Guid? bookingId = null)
    {
        if (!IsParticipant(senderId))
        {
            throw new DomainException("chat.not_participant", "Only the customer and the provider can write in this chat.");
        }

        if (photo.UploaderId != senderId)
        {
            throw new DomainException("photo.not_yours", "You can only send your own photos.");
        }

        var text = string.IsNullOrWhiteSpace(caption) ? null : caption.Trim();
        if (text is { Length: > MaxCaptionLength })
        {
            throw new DomainException("chat.caption", $"A caption can have up to {MaxCaptionLength} characters.");
        }

        return Message.Create(Id, senderId, MessageKind.Photo, text, now, photo.Id, bookingId: bookingId);
    }

    /// <summary>
    /// The card of a price request: posted in the customer's name when they ask. The apps show the booking's current
    /// state from <see cref="Message.BookingId"/>; the body is the text for the chat list.
    /// </summary>
    public Message WriteRequestCard(Guid customerId, Guid bookingId, string problem, DateTimeOffset now)
    {
        if (customerId != CustomerId)
        {
            throw new DomainException("chat.request_card", "Only the customer asks for a price.");
        }

        var text = "Asked for a price: " + problem;
        return Message.Create(Id, customerId, MessageKind.System, text.Length > MaxMessageLength ? text[..MaxMessageLength] : text, now, bookingId: bookingId);
    }

    /// <summary>
    /// A quotation card: posted by the provider when they send or revise a quotation. The apps show the version's
    /// current total and status from <see cref="Message.QuotationVersionId"/>; the body is the text for notifications.
    /// </summary>
    public Message WriteQuotationCard(Guid providerId, Guid versionId, int versionNo, decimal total, string currency, DateTimeOffset now)
    {
        if (providerId != ProviderId)
        {
            throw new DomainException("chat.quotation_card", "Only the provider posts quotation cards.");
        }

        var body = versionNo == 1 ? $"Price: {Money(total, currency)}" : $"New price: {Money(total, currency)}";
        return Message.Create(Id, providerId, MessageKind.Quotation, body, now, quotationVersionId: versionId);
    }

    /// <summary>The card of extra work found during a job. The apps show its current state from <see cref="Message.ExtraWorkId"/>.</summary>
    public Message WriteExtraCard(Guid providerId, Guid extraWorkId, string description, decimal amount, string currency, DateTimeOffset now)
    {
        if (providerId != ProviderId)
        {
            throw new DomainException("chat.extra_card", "Only the provider asks for extra work.");
        }

        return Message.Create(Id, providerId, MessageKind.System, $"Extra work: {description}, {Money(amount, currency)}", now, extraWorkId: extraWorkId);
    }

    /// <summary>A short note about what happened (for example "Accepted the price"), written in the name of the person who did it.</summary>
    public Message WriteNote(Guid actorId, string text, Guid? versionId, DateTimeOffset now)
    {
        if (!IsParticipant(actorId))
        {
            throw new DomainException("chat.not_participant", "Only the customer and the provider can write in this chat.");
        }

        return Message.Create(Id, actorId, MessageKind.System, text, now, quotationVersionId: versionId);
    }

    public static string Money(decimal amount, string currency) =>
        currency == "USD"
            ? "$" + amount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
            : amount.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " " + currency;

    /// <summary>Whether a booking is still going on (or was done), so its two people have a reason to talk.</summary>
    public static bool BookingAllowsChat(BookingStatus status) =>
        status is not (BookingStatus.Cancelled or BookingStatus.Declined or BookingStatus.Expired or BookingStatus.Rejected);
}
