using CamCare.Application.Abstractions;
using CamCare.Application.Common;
using CamCare.Application.Features.Chat;
using CamCare.Application.Features.Marketplace;
using CamCare.Domain;
using CamCare.Domain.Auth;

namespace CamCare.Application.Features.Trust;

/// <summary>A photo as the apps show it, with a link that works for an hour.</summary>
public sealed record PhotoView(Guid Id, PhotoKind Kind, string Url, string? Caption, DateTimeOffset CreatedAt);

/// <summary>A provider's own photos, for the page where they manage them.</summary>
public sealed record MyPhotosView(PhotoView? Profile, IReadOnlyList<PhotoView> Work, int MaxWork);

/// <summary>Turns stored photos into links. Public photos get longer links than chat photos: they appear on search results.</summary>
public sealed class ProviderPhotoLinks(ITrustStore store, IFileStorage storage)
{
    public static readonly TimeSpan LinkLifetime = TimeSpan.FromHours(1);

    public PhotoView View(ProviderPhoto photo) =>
        new(photo.Id, photo.Kind, storage.GetReadUrl(photo.FileKey, LinkLifetime).ToString(), photo.Caption, photo.CreatedAt);

    /// <summary>The profile photo link of each provider that has one.</summary>
    public async Task<IReadOnlyDictionary<Guid, string>> ProfileUrlsAsync(IReadOnlyCollection<Guid> providerIds, CancellationToken cancellationToken)
    {
        if (providerIds.Count == 0)
        {
            return new Dictionary<Guid, string>();
        }

        var photos = await store.ListPhotosAsync(providerIds, PhotoKind.Profile, cancellationToken);
        return photos.ToDictionary(p => p.ProviderId, p => View(p).Url);
    }

    public async Task<(PhotoView? Profile, IReadOnlyList<PhotoView> Work)> ForProviderAsync(Guid providerId, CancellationToken cancellationToken)
    {
        var photos = await store.ListPhotosAsync([providerId], null, cancellationToken);
        var profile = photos.FirstOrDefault(p => p.Kind == PhotoKind.Profile);
        var work = photos.Where(p => p.Kind == PhotoKind.Work).OrderBy(p => p.CreatedAt).ThenBy(p => p.Id).Select(View).ToList();
        return (profile is null ? null : View(profile), work);
    }
}

/// <summary>
/// Providers add a profile photo and up to 8 photos of past work, so customers can see who is coming and what they do.
/// Photos are checked and cleaned like chat photos (a real JPEG or PNG, at most 5 MB, location removed).
/// An admin can remove a photo that breaks the rules; the removal is written to the audit log.
/// </summary>
public sealed class ProviderPhotoHandler(
    ICurrentUser user,
    IProviderApplicationRepository providers,
    ITrustStore store,
    IFileStorage storage,
    ProviderPhotoLinks links,
    IAuditLog audit,
    IUnitOfWork unitOfWork,
    IClock clock)
{
    public const int MaxWorkPhotos = 8;
    public const int MaxCaptionLength = 120;

    public async Task<Result<MyPhotosView>> GetMineAsync(CancellationToken cancellationToken)
    {
        var (failure, providerId) = await ProviderAsync(cancellationToken);
        if (failure is not null)
        {
            return Guard.Fail<MyPhotosView>(failure);
        }

        return Result.Ok(await MineAsync(providerId, cancellationToken));
    }

    public async Task<Result<MyPhotosView>> AddAsync(PhotoKind kind, byte[] content, string? caption, CancellationToken cancellationToken)
    {
        var (failure, providerId) = await ProviderAsync(cancellationToken);
        if (failure is not null)
        {
            return Guard.Fail<MyPhotosView>(failure);
        }

        var text = string.IsNullOrWhiteSpace(caption) ? null : caption.Trim();
        if (text is { Length: > MaxCaptionLength })
        {
            return Result.Fail<MyPhotosView>(ErrorKind.Validation, "photo.caption", $"Keep the caption to {MaxCaptionLength} characters or fewer.");
        }

        if (kind == PhotoKind.Profile && text is not null)
        {
            text = null;
        }

        if (kind == PhotoKind.Work && (await store.ListPhotosAsync([providerId], PhotoKind.Work, cancellationToken)).Count >= MaxWorkPhotos)
        {
            return Result.Fail<MyPhotosView>(ErrorKind.Conflict, "photo.limit", $"You can show up to {MaxWorkPhotos} work photos. Remove one to add another.");
        }

        var clean = PhotoCleaner.Clean(content);
        var id = Guid.NewGuid();
        var extension = clean.MimeType == "image/png" ? "png" : "jpg";

        // A random, unguessable name: the key says nothing about the provider beyond their id folder.
        var photo = new ProviderPhoto(id, providerId, kind, $"provider-photos/{providerId:N}/{id:N}.{extension}", clean.MimeType, clean.Bytes.Length, text, clock.UtcNow);

        try
        {
            await storage.PutAsync(photo.FileKey, clean.Bytes, clean.MimeType, cancellationToken);
        }
        catch (StorageFullException ex)
        {
            return Result.Fail<MyPhotosView>(ErrorKind.Conflict, "storage.full", ex.Message);
        }

        string? replaced;
        try
        {
            replaced = await store.AddPhotoAsync(photo, cancellationToken);
        }
        catch
        {
            await storage.DeleteAsync(photo.FileKey, CancellationToken.None);
            throw;
        }

        if (replaced is not null)
        {
            await storage.DeleteAsync(replaced, CancellationToken.None);
        }

        return Result.Ok(await MineAsync(providerId, cancellationToken));
    }

    public async Task<Result<MyPhotosView>> DeleteAsync(Guid photoId, CancellationToken cancellationToken)
    {
        var (failure, providerId) = await ProviderAsync(cancellationToken);
        if (failure is not null)
        {
            return Guard.Fail<MyPhotosView>(failure);
        }

        var photo = await store.FindPhotoAsync(photoId, cancellationToken);
        if (photo is null || photo.ProviderId != providerId)
        {
            return Guard.NotFound<MyPhotosView>("photo");
        }

        await store.DeletePhotoAsync(photo.Id, cancellationToken);
        await storage.DeleteAsync(photo.FileKey, CancellationToken.None);
        return Result.Ok(await MineAsync(providerId, cancellationToken));
    }

    /// <summary>The admin sees any provider's photos, also before the application is approved.</summary>
    public async Task<Result<MyPhotosView>> GetForAdminAsync(Guid providerId, CancellationToken cancellationToken)
    {
        if (Guard.AdminWithMfa(user, out _) is { } denied)
        {
            return Guard.Fail<MyPhotosView>(denied);
        }

        if (await providers.FindAsync(providerId, cancellationToken) is null)
        {
            return Guard.NotFound<MyPhotosView>("provider");
        }

        return Result.Ok(await MineAsync(providerId, cancellationToken));
    }

    /// <summary>Removes a photo that breaks the rules (not a real photo of the work, contact details, someone else's face).</summary>
    public async Task<Result<MyPhotosView>> RemoveAsAdminAsync(Guid providerId, Guid photoId, CancellationToken cancellationToken)
    {
        if (Guard.AdminWithMfa(user, out var adminId) is { } denied)
        {
            return Guard.Fail<MyPhotosView>(denied);
        }

        var photo = await store.FindPhotoAsync(photoId, cancellationToken);
        if (photo is null || photo.ProviderId != providerId)
        {
            return Guard.NotFound<MyPhotosView>("photo");
        }

        await store.DeletePhotoAsync(photo.Id, cancellationToken);
        await audit.RecordAsync(adminId, "provider_photo.removed", "provider", providerId, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await storage.DeleteAsync(photo.FileKey, CancellationToken.None);
        return Result.Ok(await MineAsync(providerId, cancellationToken));
    }

    private async Task<MyPhotosView> MineAsync(Guid providerId, CancellationToken cancellationToken)
    {
        var (profile, work) = await links.ForProviderAsync(providerId, cancellationToken);
        return new MyPhotosView(profile, work, MaxWorkPhotos);
    }

    /// <summary>Any provider with an application may manage photos (also while waiting for approval), unless suspended.</summary>
    private async Task<(Failure? Failure, Guid ProviderId)> ProviderAsync(CancellationToken cancellationToken)
    {
        if (user.UserId is not { } id || !user.IsInRole(Roles.Provider))
        {
            return (new Failure(ErrorKind.Forbidden, "auth.provider_required", "Only providers can do this."), Guid.Empty);
        }

        var provider = await providers.FindAsync(id, cancellationToken);
        if (provider is null)
        {
            return (new Failure(ErrorKind.NotFound, "provider.not_found", "Apply as a provider first."), id);
        }

        return provider.Status == ProviderStatus.Suspended
            ? (new Failure(ErrorKind.Forbidden, "provider.suspended", "Your provider account is suspended."), id)
            : (null, id);
    }
}
