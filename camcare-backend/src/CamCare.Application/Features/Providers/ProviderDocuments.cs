using CamCare.Application.Abstractions;
using CamCare.Application.Common;
using CamCare.Application.Features.Chat;
using CamCare.Domain.Common;

namespace CamCare.Application.Features.Providers;

public sealed record DocumentUploaded(string FileKey, string DocType, string ContentType, int Size);

/// <summary>Where applicants' documents live, and how a submission proves a file is the applicant's own.</summary>
public static class ProviderDocumentFiles
{
    /// <summary>PDF scans may be larger than photos (which the cleaner limits to 5 MB).</summary>
    public const int MaxPdfBytes = 8 * 1024 * 1024;

    public static string Prefix(Guid userId) => $"provider-docs/{userId:N}/";

    /// <summary>
    /// An application may only list files its own applicant uploaded: otherwise someone who learned another person's
    /// file key could attach that person's national ID to their own application.
    /// </summary>
    public static bool BelongsTo(string fileKey, Guid userId) =>
        fileKey.StartsWith(Prefix(userId), StringComparison.Ordinal) && fileKey.Length <= 255 && !fileKey.Contains("..", StringComparison.Ordinal);

    public static bool IsDocType(string docType) =>
        docType.Length is >= 2 and <= 30 && docType.All(c => c is (>= 'a' and <= 'z') or '_');

    internal static bool IsPdf(ReadOnlySpan<byte> bytes) => bytes.StartsWith("%PDF-"u8);
}

/// <summary>
/// Stores one document for a provider application (national ID, certificate, client reference) in private storage.
/// Photos are cleaned like chat photos, so a picture of an ID card never carries the place it was taken.
/// Only admins see these files later, through links that expire.
/// </summary>
public sealed class UploadProviderDocumentHandler(ICurrentUser current, IFileStorage storage)
{
    public async Task<Result<DocumentUploaded>> HandleAsync(string docType, byte[] content, CancellationToken cancellationToken)
    {
        if (current.UserId is not { } userId)
        {
            return Result.Fail<DocumentUploaded>(ErrorKind.Unauthorized, "auth.required", "Sign in first.");
        }

        if (!ProviderDocumentFiles.IsDocType(docType))
        {
            return Result.Fail<DocumentUploaded>(ErrorKind.Validation, "provider.document_type", "Choose which document this is.");
        }

        byte[] bytes;
        string contentType;
        string extension;
        if (ProviderDocumentFiles.IsPdf(content))
        {
            if (content.Length > ProviderDocumentFiles.MaxPdfBytes)
            {
                return Result.Fail<DocumentUploaded>(ErrorKind.Validation, "provider.document_too_large", "A PDF can be at most 8 MB.");
            }

            (bytes, contentType, extension) = (content, "application/pdf", "pdf");
        }
        else
        {
            try
            {
                var photo = PhotoCleaner.Clean(content);
                (bytes, contentType, extension) = (photo.Bytes, photo.MimeType, photo.MimeType == "image/png" ? "png" : "jpg");
            }
            catch (DomainException ex)
            {
                var message = ex.Code == "photo.type" ? "Send a photo (JPEG or PNG) or a PDF." : ex.Message;
                return Result.Fail<DocumentUploaded>(ErrorKind.Validation, ex.Code == "photo.type" ? "provider.document_file_type" : ex.Code, message);
            }
        }

        var key = $"{ProviderDocumentFiles.Prefix(userId)}{Guid.NewGuid():N}.{extension}";
        try
        {
            await storage.PutAsync(key, bytes, contentType, cancellationToken);
        }
        catch (StorageFullException ex)
        {
            return Result.Fail<DocumentUploaded>(ErrorKind.Conflict, "storage.full", ex.Message);
        }

        return Result.Ok(new DocumentUploaded(key, docType, contentType, bytes.Length));
    }
}
