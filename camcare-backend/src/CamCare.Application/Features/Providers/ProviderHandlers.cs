using CamCare.Application.Abstractions;
using CamCare.Application.Common;
using CamCare.Application.Features.Admin;
using CamCare.Domain;
using CamCare.Domain.Auth;
using CamCare.Domain.Providers;

namespace CamCare.Application.Features.Providers;

public sealed record SubmitProviderApplicationCommand(
    string BusinessName,
    ProviderType Type,
    string? Bio,
    IReadOnlyList<ApplicationDocument> Documents,
    IReadOnlyList<Guid> CategoryIds);

public sealed record ApplicationStatusView(Guid ProviderId, ProviderStatus Status);

/// <summary>A person applies to offer services (use case UC-14). They get the provider role and wait for an admin.</summary>
public sealed class SubmitProviderApplicationHandler(
    ICurrentUser current,
    IUserRepository users,
    IProviderApplicationRepository applications,
    IAuditLog audit,
    IUnitOfWork unitOfWork,
    IClock clock)
{
    public async Task<Result<ApplicationStatusView>> HandleAsync(SubmitProviderApplicationCommand command, CancellationToken cancellationToken)
    {
        if (current.UserId is not { } userId)
        {
            return Result.Fail<ApplicationStatusView>(ErrorKind.Unauthorized, "auth.required", "Sign in first.");
        }

        var user = await users.FindByIdAsync(userId, cancellationToken);
        if (user is null || !user.CanSignIn)
        {
            return Result.Fail<ApplicationStatusView>(ErrorKind.Unauthorized, "auth.required", "Sign in first.");
        }

        if (command.Documents.Any(d => !ProviderDocumentFiles.BelongsTo(d.FileKey, userId)))
        {
            return Result.Fail<ApplicationStatusView>(ErrorKind.Validation, "provider.document_unknown", "Upload each document again, then send the application.");
        }

        var categories = command.CategoryIds.Distinct().ToList();
        if (categories.Count == 0 || await applications.CountActiveCategoriesAsync(categories, cancellationToken) != categories.Count)
        {
            return Result.Fail<ApplicationStatusView>(ErrorKind.Validation, "provider.category_unknown", "Choose categories from the list.");
        }

        var now = clock.UtcNow;
        var application = await applications.FindAsync(userId, cancellationToken);
        if (application is null)
        {
            application = ProviderApplication.Start(userId, command.BusinessName, command.Type, command.Bio, now);
            await applications.AddAsync(application, cancellationToken);
        }
        else if (application.Status == ProviderStatus.Rejected)
        {
            // Sending a rejected application again also brings the corrected name, type and description.
            application.SetDetails(command.BusinessName, command.Type, command.Bio, now);
        }

        var required = await applications.RequiredDocTypesAsync(categories, cancellationToken);
        application.Submit(command.Documents, categories, required, now);

        user.AddRole(UserRole.Provider);
        await audit.RecordAsync(userId, "provider.submitted", "provider", userId, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Ok(new ApplicationStatusView(userId, application.Status));
    }
}

/// <summary>
/// The applicant corrects an application that an admin has not decided yet. Documents that are not sent again stay as
/// they were. Once it is decided this is refused: nobody can swap a name or an ID after an admin checked it.
/// </summary>
public sealed class ChangeProviderApplicationHandler(
    ICurrentUser current,
    IProviderApplicationRepository applications,
    IFileStorage storage,
    IAuditLog audit,
    IUnitOfWork unitOfWork,
    IClock clock)
{
    public async Task<Result<ApplicationStatusView>> HandleAsync(SubmitProviderApplicationCommand command, CancellationToken cancellationToken)
    {
        if (current.UserId is not { } userId)
        {
            return Result.Fail<ApplicationStatusView>(ErrorKind.Unauthorized, "auth.required", "Sign in first.");
        }

        var application = await applications.FindAsync(userId, cancellationToken);
        if (application is null)
        {
            return Result.Fail<ApplicationStatusView>(ErrorKind.NotFound, "provider.no_application", "You have not applied yet.");
        }

        if (application.Status != ProviderStatus.Pending)
        {
            return Result.Fail<ApplicationStatusView>(ErrorKind.Conflict, "provider.already_decided", "An admin has already decided this application, so it can no longer be changed.");
        }

        if (command.Documents.Any(d => !ProviderDocumentFiles.BelongsTo(d.FileKey, userId)))
        {
            return Result.Fail<ApplicationStatusView>(ErrorKind.Validation, "provider.document_unknown", "Upload each document again, then save.");
        }

        var categories = command.CategoryIds.Distinct().ToList();
        if (categories.Count == 0 || await applications.CountActiveCategoriesAsync(categories, cancellationToken) != categories.Count)
        {
            return Result.Fail<ApplicationStatusView>(ErrorKind.Validation, "provider.category_unknown", "Choose categories from the list.");
        }

        var now = clock.UtcNow;
        var required = await applications.RequiredDocTypesAsync(categories, cancellationToken);
        application.SetDetails(command.BusinessName, command.Type, command.Bio, now);
        var unused = application.Change(command.Documents, categories, required, now);
        await audit.RecordAsync(userId, "provider.application_changed", "provider", userId, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        // Replaced identity documents are not kept. After the save: a file left behind is harmless, a missing one is not.
        foreach (var key in unused)
        {
            try
            {
                await storage.DeleteAsync(key, CancellationToken.None);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Best effort; nothing refers to the file any more.
            }
        }

        return Result.Ok(new ApplicationStatusView(userId, application.Status));
    }
}

/// <param name="SeenVersion">The version of the application the admin was reading, from the review page.</param>
public sealed record DecideProviderApplicationCommand(Guid ProviderId, bool Approve, string? Reason, DateTimeOffset? SeenVersion = null);

/// <summary>An admin with a second factor approves or rejects an application (use case UC-17).</summary>
public sealed class DecideProviderApplicationHandler(
    ICurrentUser current,
    IProviderApplicationRepository applications,
    IAuditLog audit,
    IUnitOfWork unitOfWork,
    IClock clock)
{
    public async Task<Result<ApplicationStatusView>> HandleAsync(DecideProviderApplicationCommand command, CancellationToken cancellationToken)
    {
        // The API checks this too; checking again here keeps the rule in force even if another caller is added later.
        if (current.UserId is not { } adminId || !current.IsInRole(Roles.Admin) || !current.HasAuthMethod(AuthMethods.Mfa))
        {
            return Result.Fail<ApplicationStatusView>(ErrorKind.Forbidden, "auth.admin_mfa_required", "An admin signed in with a second factor is required.");
        }

        var application = await applications.FindAsync(command.ProviderId, cancellationToken);
        if (application is null)
        {
            return Result.Fail<ApplicationStatusView>(ErrorKind.NotFound, "provider.not_found", "That application does not exist.");
        }

        // The applicant may correct a waiting application, so an admin only decides on the version they read.
        if (command.SeenVersion is { } seen && application.Status == ProviderStatus.Pending && seen != application.UpdatedAt)
        {
            return Result.Fail<ApplicationStatusView>(ErrorKind.Conflict, "provider.changed", "The applicant changed this application while you were reading it. Check the new version, then decide.");
        }

        var now = clock.UtcNow;
        if (command.Approve)
        {
            application.Approve(adminId, command.Reason, now);
        }
        else
        {
            application.Reject(adminId, command.Reason ?? string.Empty, now);
        }

        await audit.RecordAsync(adminId, command.Approve ? "provider.approved" : "provider.rejected", "provider", application.Id, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Ok(new ApplicationStatusView(application.Id, application.Status));
    }
}

public sealed class ListPendingApplicationsHandler(ICurrentUser current, IProviderApplicationRepository applications)
{
    public async Task<Result<IReadOnlyList<PendingApplicationSummary>>> HandleAsync(CancellationToken cancellationToken)
    {
        if (current.UserId is null || !current.IsInRole(Roles.Admin) || !current.HasAuthMethod(AuthMethods.Mfa))
        {
            return Result.Fail<IReadOnlyList<PendingApplicationSummary>>(ErrorKind.Forbidden, "auth.admin_mfa_required", "An admin signed in with a second factor is required.");
        }

        return Result.Ok(await applications.ListPendingAsync(cancellationToken));
    }
}

/// <summary>The admin's history of applications: approved or rejected ones, so a decision can be looked up later.</summary>
public sealed class ListDecidedApplicationsHandler(ICurrentUser current, IProviderApplicationRepository applications)
{
    public async Task<Result<AdminPage<DecidedApplicationSummary>>> HandleAsync(bool approved, string? search, int? page, int? pageSize, CancellationToken cancellationToken)
    {
        if (!AdminGuard.IsAdmin(current))
        {
            return AdminGuard.Denied<AdminPage<DecidedApplicationSummary>>();
        }

        var (number, size) = AdminGuard.Paging(page, pageSize);
        var (items, total) = await applications.ListDecidedAsync(approved, AdminGuard.Search(search), number, size, cancellationToken);
        return Result.Ok(new AdminPage<DecidedApplicationSummary>(items, total, number, size));
    }
}

public sealed record MyDocumentView(string DocType, DocStatus Status, string? RejectReason, DateTimeOffset UploadedAt);

/// <summary>
/// A person's own application, as the web platform shows it: where it stands, what was sent, and the admin's reason
/// when it was rejected (so they can fix it and send it again).
/// </summary>
public sealed record MyApplicationView(
    Guid ProviderId,
    ProviderStatus Status,
    string BusinessName,
    ProviderType Type,
    string? Bio,
    IReadOnlyList<Guid> CategoryIds,
    IReadOnlyList<MyDocumentView> Documents,
    string? DecisionNote,
    DateTimeOffset? SubmittedAt,
    DateTimeOffset? VerifiedAt);

public sealed class GetMyApplicationHandler(ICurrentUser current, IProviderApplicationRepository applications)
{
    public async Task<Result<MyApplicationView>> HandleAsync(CancellationToken cancellationToken)
    {
        if (current.UserId is not { } userId)
        {
            return Result.Fail<MyApplicationView>(ErrorKind.Unauthorized, "auth.required", "Sign in first.");
        }

        var application = await applications.FindAsync(userId, cancellationToken);
        if (application is null)
        {
            return Result.Fail<MyApplicationView>(ErrorKind.NotFound, "provider.no_application", "You have not applied yet.");
        }

        // The newest file of each type is the one that counts (a resubmission adds files, it does not replace rows).
        var documents = application.Documents
            .GroupBy(d => d.DocType)
            .Select(g => g.OrderByDescending(d => d.CreatedAt).First())
            .OrderBy(d => d.DocType, StringComparer.Ordinal)
            .Select(d => new MyDocumentView(d.DocType, d.Status, d.RejectReason, d.CreatedAt))
            .ToList();
        var last = application.Verifications.OrderByDescending(v => v.SubmittedAt).FirstOrDefault();

        return Result.Ok(new MyApplicationView(
            application.Id,
            application.Status,
            application.BusinessName,
            application.Type,
            application.Bio,
            application.Categories.Select(c => c.CategoryId).ToList(),
            documents,
            application.Status == ProviderStatus.Rejected ? last?.DecisionNote : null,
            last?.SubmittedAt,
            application.VerifiedAt));
    }
}

/// <summary>Which documents the chosen categories need, so the form can ask for exactly those.</summary>
public sealed class RequiredDocumentsHandler(IProviderApplicationRepository applications)
{
    public async Task<IReadOnlyList<string>> HandleAsync(IReadOnlyCollection<Guid> categoryIds, CancellationToken cancellationToken) =>
        categoryIds.Count == 0
            ? []
            : (await applications.RequiredDocTypesAsync(categoryIds, cancellationToken)).OrderBy(d => d, StringComparer.Ordinal).ToList();
}

public sealed record UpdateProviderProfileCommand(string? Bio);

/// <summary>A provider changes the description on their public profile (Settings).</summary>
public sealed class UpdateProviderProfileHandler(ICurrentUser current, IProviderApplicationRepository applications, IUnitOfWork unitOfWork, IClock clock, GetMyApplicationHandler reload)
{
    public async Task<Result<MyApplicationView>> HandleAsync(UpdateProviderProfileCommand command, CancellationToken cancellationToken)
    {
        if (current.UserId is not { } userId || !current.IsInRole(Roles.Provider))
        {
            return Result.Fail<MyApplicationView>(ErrorKind.Forbidden, "auth.provider_required", "Only providers can do this.");
        }

        var application = await applications.FindAsync(userId, cancellationToken);
        if (application is null)
        {
            return Result.Fail<MyApplicationView>(ErrorKind.NotFound, "provider.no_application", "You have not applied yet.");
        }

        application.UpdateBio(command.Bio, clock.UtcNow);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await reload.HandleAsync(cancellationToken);
    }
}
