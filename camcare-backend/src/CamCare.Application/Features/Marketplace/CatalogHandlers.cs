using CamCare.Application.Abstractions;
using CamCare.Application.Common;
using CamCare.Domain;
using CamCare.Domain.Catalog;

namespace CamCare.Application.Features.Marketplace;

public sealed record CategoryCommand(string NameEn, string? NameKm, string? IconKey, BookingType DefaultBookingType, int SortOrder, decimal? CommissionOverride, IReadOnlyList<string> RequiredDocuments);

/// <summary>Admins manage categories as data, so new trades need no new app release (UC-18).</summary>
public sealed class CategoryAdminHandler(ICurrentUser user, ICatalogRepository catalog, IAuditLog audit, IUnitOfWork unitOfWork)
{
    public async Task<Result<IReadOnlyList<CategoryAdminView>>> ListAsync(CancellationToken cancellationToken)
    {
        if (Guard.AdminWithMfa(user, out _) is { } denied)
        {
            return Guard.Fail<IReadOnlyList<CategoryAdminView>>(denied);
        }

        var all = await catalog.ListCategoriesAsync(includeRetired: true, cancellationToken);
        return Result.Ok<IReadOnlyList<CategoryAdminView>>(all.OrderBy(c => c.SortOrder).ThenBy(c => c.NameEn, StringComparer.Ordinal).Select(CategoryAdminView.From).ToList());
    }

    public async Task<Result<CategoryAdminView>> CreateAsync(CategoryCommand command, CancellationToken cancellationToken)
    {
        if (Guard.AdminWithMfa(user, out var adminId) is { } denied)
        {
            return Guard.Fail<CategoryAdminView>(denied);
        }

        if (await catalog.CategoryNameExistsAsync(command.NameEn.Trim(), null, cancellationToken))
        {
            return Result.Fail<CategoryAdminView>(ErrorKind.Conflict, "category.duplicate", "A category with this name already exists.");
        }

        var category = Category.Create(command.NameEn, command.NameKm, command.IconKey, command.DefaultBookingType, command.SortOrder, command.RequiredDocuments);
        category.ChangeSettings(command.DefaultBookingType, command.SortOrder, command.CommissionOverride);
        await catalog.AddCategoryAsync(category, cancellationToken);
        await audit.RecordAsync(adminId, "category.created", "category", category.Id, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Ok(CategoryAdminView.From(category));
    }

    public async Task<Result<CategoryAdminView>> UpdateAsync(Guid id, CategoryCommand command, CancellationToken cancellationToken)
    {
        if (Guard.AdminWithMfa(user, out var adminId) is { } denied)
        {
            return Guard.Fail<CategoryAdminView>(denied);
        }

        var category = await catalog.FindCategoryAsync(id, cancellationToken);
        if (category is null)
        {
            return Guard.NotFound<CategoryAdminView>("category");
        }

        if (await catalog.CategoryNameExistsAsync(command.NameEn.Trim(), id, cancellationToken))
        {
            return Result.Fail<CategoryAdminView>(ErrorKind.Conflict, "category.duplicate", "A category with this name already exists.");
        }

        category.Rename(command.NameEn, command.NameKm, command.IconKey);
        category.ChangeSettings(command.DefaultBookingType, command.SortOrder, command.CommissionOverride);
        category.SetRequiredDocuments(command.RequiredDocuments);
        await audit.RecordAsync(adminId, "category.updated", "category", category.Id, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Ok(CategoryAdminView.From(category));
    }

    public async Task<Result<CategoryAdminView>> SetActiveAsync(Guid id, bool active, CancellationToken cancellationToken)
    {
        if (Guard.AdminWithMfa(user, out var adminId) is { } denied)
        {
            return Guard.Fail<CategoryAdminView>(denied);
        }

        var category = await catalog.FindCategoryAsync(id, cancellationToken);
        if (category is null)
        {
            return Guard.NotFound<CategoryAdminView>("category");
        }

        if (active)
        {
            category.Restore();
        }
        else
        {
            category.Retire();
        }

        await audit.RecordAsync(adminId, active ? "category.restored" : "category.retired", "category", category.Id, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Ok(CategoryAdminView.From(category));
    }
}

public sealed record ServiceCommand(Guid CategoryId, string TitleEn, string? TitleKm, string? Description, BookingType BookingType, decimal? BasePrice, string Currency, int? DurationMinutes);

/// <summary>A verified provider manages the services they offer, only in categories an admin approved them for.</summary>
public sealed class ProviderServicesHandler(ICurrentUser user, IProviderDirectory directory, ICatalogRepository catalog, IUnitOfWork unitOfWork)
{
    public const int MaxServicesPerProvider = 30;

    public async Task<Result<IReadOnlyList<ServiceView>>> ListMineAsync(CancellationToken cancellationToken)
    {
        var (denied, providerId) = await Guard.VerifiedProviderAsync(user, directory, cancellationToken);
        if (denied is not null)
        {
            return Guard.Fail<IReadOnlyList<ServiceView>>(denied);
        }

        var services = await catalog.ListServicesAsync(providerId, activeOnly: false, cancellationToken);
        return Result.Ok<IReadOnlyList<ServiceView>>(services.Select(s => ServiceView.From(s)).ToList());
    }

    public async Task<Result<ServiceView>> CreateAsync(ServiceCommand command, CancellationToken cancellationToken)
    {
        var (denied, providerId) = await Guard.VerifiedProviderAsync(user, directory, cancellationToken);
        if (denied is not null)
        {
            return Guard.Fail<ServiceView>(denied);
        }

        if (await CheckCategoryAsync(providerId, command.CategoryId, cancellationToken) is { } categoryProblem)
        {
            return Guard.Fail<ServiceView>(categoryProblem);
        }

        if ((await catalog.ListServicesAsync(providerId, activeOnly: false, cancellationToken)).Count >= MaxServicesPerProvider)
        {
            return Result.Fail<ServiceView>(ErrorKind.Validation, "service.limit", $"A provider can list at most {MaxServicesPerProvider} services.");
        }

        var service = ProviderService.Create(providerId, command.CategoryId, command.TitleEn, command.TitleKm, command.Description, command.BookingType, command.BasePrice, command.Currency, command.DurationMinutes);
        await catalog.AddServiceAsync(service, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Ok(ServiceView.From(service));
    }

    public async Task<Result<ServiceView>> UpdateAsync(Guid serviceId, ServiceCommand command, CancellationToken cancellationToken)
    {
        var (denied, providerId) = await Guard.VerifiedProviderAsync(user, directory, cancellationToken);
        if (denied is not null)
        {
            return Guard.Fail<ServiceView>(denied);
        }

        var service = await catalog.FindServiceAsync(serviceId, cancellationToken);
        if (service is null || service.ProviderId != providerId)
        {
            return Guard.NotFound<ServiceView>("service");
        }

        if (command.CategoryId != service.CategoryId)
        {
            return Result.Fail<ServiceView>(ErrorKind.Validation, "service.category_fixed", "A service cannot move to another category. Create a new service instead.");
        }

        service.Change(command.TitleEn, command.TitleKm, command.Description, command.BookingType, command.BasePrice, command.Currency, command.DurationMinutes);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Ok(ServiceView.From(service));
    }

    public async Task<Result<ServiceView>> SetActiveAsync(Guid serviceId, bool active, CancellationToken cancellationToken)
    {
        var (denied, providerId) = await Guard.VerifiedProviderAsync(user, directory, cancellationToken);
        if (denied is not null)
        {
            return Guard.Fail<ServiceView>(denied);
        }

        var service = await catalog.FindServiceAsync(serviceId, cancellationToken);
        if (service is null || service.ProviderId != providerId)
        {
            return Guard.NotFound<ServiceView>("service");
        }

        if (active && await CheckCategoryAsync(providerId, service.CategoryId, cancellationToken) is { } categoryProblem)
        {
            return Guard.Fail<ServiceView>(categoryProblem);
        }

        if (active)
        {
            service.Activate();
        }
        else
        {
            service.Deactivate();
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Ok(ServiceView.From(service));
    }

    private async Task<Failure?> CheckCategoryAsync(Guid providerId, Guid categoryId, CancellationToken cancellationToken)
    {
        var category = await catalog.FindCategoryAsync(categoryId, cancellationToken);
        if (category is null || !category.IsActive)
        {
            return new Failure(ErrorKind.Validation, "category.unknown", "Choose an active category from the list.");
        }

        return await catalog.IsApprovedForCategoryAsync(providerId, categoryId, cancellationToken)
            ? null
            : new Failure(ErrorKind.Forbidden, "category.not_approved", "You are not approved for this category. Apply for it first.");
    }
}
