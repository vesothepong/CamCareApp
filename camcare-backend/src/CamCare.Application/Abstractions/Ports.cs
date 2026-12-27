using CamCare.Domain;

namespace CamCare.Application.Abstractions;

public interface IClock
{
    DateTimeOffset UtcNow { get; }
}

public interface ICurrentUser
{
    Guid? UserId { get; }

    bool IsInRole(string role);

    /// <summary>True if the session proved identity in this way (see AuthMethods), for example a second factor.</summary>
    bool HasAuthMethod(string method);
}

public interface IUnitOfWork
{
    /// <summary>Saves everything and completes the transaction.</summary>
    Task SaveChangesAsync(CancellationToken cancellationToken);

    /// <summary>Saves what has changed so far but keeps the transaction open until <see cref="SaveChangesAsync"/>. Used when the database must see two status steps one after the other.</summary>
    Task CheckpointAsync(CancellationToken cancellationToken);
}

public sealed record CategoryRecord(Guid Id, string NameEn, string? NameKm, BookingType DefaultBookingType, int SortOrder);

/// <summary>Read-only catalog queries for the public category list.</summary>
public interface ICatalogReadStore
{
    Task<IReadOnlyList<CategoryRecord>> ListActiveCategoriesAsync(CancellationToken cancellationToken);
}

public interface IProviderDirectory
{
    Task<ProviderStatus?> GetStatusAsync(Guid providerId, CancellationToken cancellationToken);

    /// <summary>Verified and not paused: whether new customers can book them.</summary>
    Task<bool> IsListedAsync(Guid providerId, CancellationToken cancellationToken);

    /// <summary>Whether customers book this provider's fixed-price services at once, without waiting for an answer.</summary>
    Task<bool> BooksInstantlyAsync(Guid providerId, CancellationToken cancellationToken);
}
