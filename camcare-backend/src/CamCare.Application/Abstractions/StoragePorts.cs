using CamCare.Domain.Messaging;

namespace CamCare.Application.Abstractions;

/// <summary>
/// Private file storage: Cloudflare R2 (or any S3-compatible store) in real use, a capped local folder otherwise.
/// Files are never public. They are read through short-lived signed links given only to people allowed to see them.
/// </summary>
public interface IFileStorage
{
    Task PutAsync(string key, byte[] content, string contentType, CancellationToken cancellationToken);

    /// <summary>A link that works for a short time only, then expires.</summary>
    Uri GetReadUrl(string key, TimeSpan validFor);

    Task DeleteAsync(string key, CancellationToken cancellationToken);
}

public interface IAttachmentRepository
{
    Task AddAsync(Attachment attachment, CancellationToken cancellationToken);

    Task<IReadOnlyList<Attachment>> FindManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);
}

/// <summary>Development only: opens a file from a signed local link (the R2 store serves its own links).</summary>
public interface ISignedFileReader
{
    (string Path, string ContentType)? Open(string key, string? expires, string? signature);
}

/// <summary>The storage service refused or did not answer (for example a wrong or deleted R2 key). The API answers 503 and logs the reason.</summary>
public sealed class StorageUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Storage is full (the local development cap). Delete test data or configure R2.</summary>
public sealed class StorageFullException(string message) : Exception(message);
