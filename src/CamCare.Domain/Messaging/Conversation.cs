using CamCare.Domain.Bookings;
using CamCare.Domain.Common;

namespace CamCare.Domain.Messaging;

/// <summary>
/// A chat between one customer and one provider: either about a booking (one per booking) or an enquiry before
/// booking (one per customer and provider pair). Only these two people can read or write in it (BR-10).
/// </summary>
public sealed class Conversation : Entity
{
    public const int MaxMessageLength = 2000;

    private Conversation()
    {
    }

    public Guid? BookingId { get; private set; }
    public Guid CustomerId { get; private set; }
    public Guid ProviderId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    public static Conversation ForBooking(Booking booking, DateTimeOffset now) => new()
    {
        BookingId = booking.Id,
        CustomerId = booking.CustomerId,
        ProviderId = booking.ProviderId,
        CreatedAt = now,
    };

    public static Conversation Enquiry(Guid customerId, Guid providerId, DateTimeOffset now)
    {
        if (customerId == providerId)
        {
            throw new DomainException("chat.self", "You cannot start a chat with yourself.");
        }

        return new Conversation { CustomerId = customerId, ProviderId = providerId, CreatedAt = now };
    }

    public bool IsParticipant(Guid userId) => userId == CustomerId || userId == ProviderId;

    public Guid OtherParty(Guid userId) => userId == CustomerId ? ProviderId : CustomerId;

    /// <summary>Writes a text message. The caller checks that the booking (if any) still allows chatting.</summary>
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
    public Message WritePhoto(Guid senderId, Attachment photo, string? caption, DateTimeOffset now)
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

        return Message.Create(Id, senderId, MessageKind.Photo, text, now, photo.Id);
    }

    /// <summary>
    /// A quotation card: posted by the provider when they send or revise a quotation. The apps show the version's
    /// current total and status from <see cref="Message.QuotationVersionId"/>; the body is the text for notifications.
    /// </summary>
    public Message WriteQuotationCard(Guid providerId, Guid versionId, int versionNo, decimal total, string currency, DateTimeOffset now)
    {
        if (BookingId is null || providerId != ProviderId)
        {
            throw new DomainException("chat.quotation_card", "Only the provider posts quotation cards, and only in a booking chat.");
        }

        var body = versionNo == 1 ? $"Quotation: {Money(total, currency)}" : $"Revised quotation (version {versionNo}): {Money(total, currency)}";
        return Message.Create(Id, providerId, MessageKind.Quotation, body, now, quotationVersionId: versionId);
    }

    /// <summary>A short note about what happened (for example "Accepted the quotation"), written in the name of the person who did it.</summary>
    public Message WriteNote(Guid actorId, string text, Guid? versionId, DateTimeOffset now)
    {
        if (!IsParticipant(actorId))
        {
            throw new DomainException("chat.not_participant", "Only the customer and the provider can write in this chat.");
        }

        return Message.Create(Id, actorId, MessageKind.System, text, now, quotationVersionId: versionId);
    }

    private static string Money(decimal amount, string currency) =>
        currency == "USD"
            ? "$" + amount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
            : amount.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " " + currency;

    /// <summary>A booking chat closes for new messages when the booking ended without a job; reading stays possible.</summary>
    public static bool BookingAllowsChat(BookingStatus status) =>
        status is not (BookingStatus.Cancelled or BookingStatus.Declined or BookingStatus.Expired or BookingStatus.Rejected);
}
