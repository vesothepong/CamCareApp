using CamCare.Application.Abstractions;
using CamCare.Application.Common;
using CamCare.Application.Features.Chat;
using CamCare.Application.Features.Marketplace;
using CamCare.Application.Features.Trust;
using CamCare.Domain;
using CamCare.Domain.Bookings;
using CamCare.Domain.Messaging;

namespace CamCare.Application.Features.MoneySafety;

/// <summary>
/// When the parts of a job cost more than $20, the provider adds a photo of the receipt (or of the parts) before the job can
/// be marked done. The customer sees what they paid for, and labour can't be written as parts to save the commission.
/// </summary>
public sealed class PartsReceipt(IQuotationRepository quotations, IExtraWorkRepository extras, IProviderCheckStore checks)
{
    public const int MaxPhotos = 3;

    public static decimal Limit(string currency) => currency == "KHR" ? 80_000m : 20m;

    /// <summary>What the customer paid for parts: in the price they accepted, and in extra work they paid.</summary>
    public async Task<decimal> PartsAsync(Booking booking, CancellationToken cancellationToken)
    {
        var parts = (await extras.ListAsync(booking.Id, cancellationToken)).Where(e => e.Status == ExtraWorkStatus.Paid).Sum(e => e.PartsAmount);
        if (booking.AcceptedVersionId is { } versionId)
        {
            parts += (await quotations.FindVersionsAsync([versionId], cancellationToken)).SelectMany(v => v.Lines).Where(l => l.Kind == LineKind.Material).Sum(l => l.Amount.Amount);
        }

        return parts;
    }

    public async Task<bool> IsMissingAsync(Booking booking, CancellationToken cancellationToken) =>
        await PartsAsync(booking, cancellationToken) > Limit(booking.Currency) && (await checks.ListReceiptsAsync(booking.Id, cancellationToken)).Count == 0;
}

public sealed class PartsReceiptHandler(
    ICurrentUser user, IBookingRepository bookings, IProviderCheckStore checks, IAttachmentRepository attachments, IFileStorage storage, BookingMoneyHandler views, IUnitOfWork unitOfWork, IClock clock)
{
    public async Task<Result<BookingMoneyView>> AddAsync(Guid bookingId, byte[] photo, CancellationToken cancellationToken)
    {
        if (Guard.SignedIn(user, out var userId) is { } denied)
        {
            return Guard.Fail<BookingMoneyView>(denied);
        }

        var booking = await bookings.FindAsync(bookingId, cancellationToken);
        if (booking is null || booking.ProviderId != userId)
        {
            return Guard.NotFound<BookingMoneyView>("booking");
        }

        if (booking.Status is not (BookingStatus.Paid or BookingStatus.InProgress))
        {
            return Result.Fail<BookingMoneyView>(ErrorKind.Conflict, "receipt.not_now", "A receipt can be added until the job is marked done.");
        }

        if ((await checks.ListReceiptsAsync(bookingId, cancellationToken)).Count >= PartsReceipt.MaxPhotos)
        {
            return Result.Fail<BookingMoneyView>(ErrorKind.Conflict, "receipt.limit", $"A job can have {PartsReceipt.MaxPhotos} receipt photos.");
        }

        var now = clock.UtcNow;
        var clean = PhotoCleaner.Clean(photo);
        var attachment = Attachment.ReceiptPhoto(userId, bookingId, clean.MimeType, clean.Bytes.Length, now);
        try
        {
            await storage.PutAsync(attachment.FileKey, clean.Bytes, clean.MimeType, cancellationToken);
        }
        catch (StorageFullException ex)
        {
            return Result.Fail<BookingMoneyView>(ErrorKind.Conflict, "storage.full", ex.Message);
        }

        var saved = false;
        try
        {
            await attachments.AddAsync(attachment, cancellationToken);
            await unitOfWork.CheckpointAsync(cancellationToken);
            await checks.AddReceiptAsync(bookingId, attachment.Id, now, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            saved = true;
        }
        finally
        {
            if (!saved)
            {
                await storage.DeleteAsync(attachment.FileKey, CancellationToken.None);
            }
        }

        return await views.GetAsync(bookingId, cancellationToken);
    }
}
