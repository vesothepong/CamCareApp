using CamCare.Application.Abstractions;
using CamCare.Application.Common;
using CamCare.Domain;
using CamCare.Domain.Auth;

namespace CamCare.Application.Features.Providers;

/// <summary>One uploaded document as an admin sees it, with a private link that works for <see cref="ApplicationReviewHandler.LinkLifetime"/>.</summary>
public sealed record ReviewDocumentView(Guid Id, string DocType, DocStatus Status, string? RejectReason, DateTimeOffset UploadedAt, bool IsPdf, Uri Url, bool Current);

/// <summary>One time the application was sent, and what the admin decided.</summary>
public sealed record ReviewDecisionView(DocStatus Status, string? Note, DateTimeOffset SubmittedAt, DateTimeOffset? DecidedAt);

/// <summary>Everything an admin needs to decide an application: who applied, what they offer, their documents and the history.</summary>
public sealed record ApplicationReviewView(
    Guid ProviderId,
    ProviderStatus Status,
    string BusinessName,
    ProviderType Type,
    string? Bio,
    string ApplicantName,
    string? Phone,
    string? Email,
    IReadOnlyList<Guid> CategoryIds,
    IReadOnlyList<ReviewDocumentView> Documents,
    IReadOnlyList<ReviewDecisionView> History,
    DateTimeOffset? SubmittedAt,
    DateTimeOffset? ChangedAt,
    DateTimeOffset Version);

/// <summary>
/// An admin opens one application to review it (UC-17). Identity documents are private, so every opening is written to
/// the audit log, and the document links expire after a few minutes.
/// </summary>
public sealed class ApplicationReviewHandler(
    ICurrentUser current,
    IProviderApplicationRepository applications,
    IUserRepository users,
    IFileStorage files,
    IAuditLog audit,
    IUnitOfWork unitOfWork)
{
    public static readonly TimeSpan LinkLifetime = TimeSpan.FromMinutes(10);

    /// <summary>When a waiting application was corrected after sending. Sending itself also touches the row, a moment apart.</summary>
    private static DateTimeOffset? ChangedAt(Domain.Providers.ProviderApplication application, Domain.Providers.ProviderVerification? latest) =>
        application.Status == ProviderStatus.Pending && latest is not null && application.UpdatedAt - latest.SubmittedAt > TimeSpan.FromSeconds(5) ? application.UpdatedAt : null;

    public async Task<Result<ApplicationReviewView>> HandleAsync(Guid providerId, CancellationToken cancellationToken)
    {
        if (current.UserId is not { } adminId || !current.IsInRole(Roles.Admin) || !current.HasAuthMethod(AuthMethods.Mfa))
        {
            return Result.Fail<ApplicationReviewView>(ErrorKind.Forbidden, "auth.admin_mfa_required", "An admin signed in with a second factor is required.");
        }

        var application = await applications.FindAsync(providerId, cancellationToken);
        if (application is null)
        {
            return Result.Fail<ApplicationReviewView>(ErrorKind.NotFound, "provider.not_found", "That application does not exist.");
        }

        var user = await users.FindByIdAsync(providerId, cancellationToken);
        var history = application.Verifications.OrderByDescending(v => v.SubmittedAt).ToList();
        var latest = history.FirstOrDefault();

        // Documents uploaded with the latest submission are the ones to decide on; older ones stay visible as history.
        var documents = application.Documents
            .OrderByDescending(d => d.CreatedAt)
            .ThenBy(d => d.DocType, StringComparer.Ordinal)
            .Select(d => new ReviewDocumentView(
                d.Id,
                d.DocType,
                d.Status,
                d.RejectReason,
                d.CreatedAt,
                d.FileKey.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase),
                files.GetReadUrl(d.FileKey, LinkLifetime),
                latest is not null && d.CreatedAt >= latest.SubmittedAt))
            .ToList();

        await audit.RecordAsync(adminId, "provider.application_viewed", "provider", application.Id, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return Result.Ok(new ApplicationReviewView(
            application.Id,
            application.Status,
            application.BusinessName,
            application.Type,
            application.Bio,
            user?.DisplayName ?? application.BusinessName,
            user?.Phone,
            user?.Email,
            application.Categories.Select(c => c.CategoryId).ToList(),
            documents,
            history.Select(v => new ReviewDecisionView(v.Status, v.DecisionNote, v.SubmittedAt, v.DecidedAt)).ToList(),
            latest?.SubmittedAt,
            ChangedAt(application, latest),
            application.UpdatedAt));
    }
}
