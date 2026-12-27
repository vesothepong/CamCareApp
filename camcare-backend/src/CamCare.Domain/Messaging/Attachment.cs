using CamCare.Domain.Common;

namespace CamCare.Domain.Messaging;

/// <summary>A stored file (a chat photo). The file itself lives in object storage under <see cref="FileKey"/>; only this record is in the database.</summary>
public sealed class Attachment : Entity
{
    private Attachment()
    {
    }

    public Guid UploaderId { get; private set; }
    public string FileKey { get; private set; } = null!;
    public string MimeType { get; private set; } = null!;
    public long SizeBytes { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    public static Attachment ChatPhoto(Guid uploaderId, Guid conversationId, string mimeType, long sizeBytes, DateTimeOffset now) =>
        New("chat", uploaderId, conversationId, mimeType, sizeBytes, now);

    /// <summary>A photo sent with a problem report, or with the customer's side of it.</summary>
    public static Attachment ProblemPhoto(Guid uploaderId, Guid bookingId, string mimeType, long sizeBytes, DateTimeOffset now) =>
        New("problems", uploaderId, bookingId, mimeType, sizeBytes, now);

    /// <summary>The receipt for the parts of a job, or the parts themselves.</summary>
    public static Attachment ReceiptPhoto(Guid uploaderId, Guid bookingId, string mimeType, long sizeBytes, DateTimeOffset now) =>
        New("receipts", uploaderId, bookingId, mimeType, sizeBytes, now);

    private static Attachment New(string folder, Guid uploaderId, Guid ownerId, string mimeType, long sizeBytes, DateTimeOffset now)
    {
        var extension = mimeType switch
        {
            "image/jpeg" => "jpg",
            "image/png" => "png",
            _ => throw new DomainException("photo.type", "Send a JPEG or PNG photo."),
        };

        var attachment = new Attachment { UploaderId = uploaderId, MimeType = mimeType, SizeBytes = sizeBytes, CreatedAt = now };

        // A random, unguessable name: the key reveals nothing about the user or the photo.
        attachment.FileKey = $"{folder}/{ownerId:N}/{attachment.Id:N}.{extension}";
        return attachment;
    }
}
