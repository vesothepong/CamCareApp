using CamCare.Application.Abstractions;
using CamCare.Application.Common;
using CamCare.Application.Features.Admin;
using CamCare.Application.Features.Alerts;
using CamCare.Application.Features.Marketplace;

namespace CamCare.Application.Features.Trust;

public sealed record HideReviewRequest(string? Reason);

public sealed record AdminReviewPage(IReadOnlyList<AdminReviewRecord> Items, int Total, int Page, int PageSize);

/// <summary>
/// Admins read every review and hide one that breaks the rules (insults, personal details, not about the job, fake),
/// always with a reason that is kept. A hidden review leaves the provider's rating at once and can be shown again.
/// The author is told their review was hidden. Reviews are never deleted: the record stays.
/// </summary>
public sealed class AdminReviewHandler(ICurrentUser user, ITrustStore store, IAlerts alerts, IAuditLog audit, IUnitOfWork unitOfWork, IClock clock)
{
    public const int MinReasonLength = 3;
    public const int MaxReasonLength = 300;

    public async Task<Result<AdminReviewPage>> ListAsync(ReviewFilter filter, string? search, int? page, int? pageSize, CancellationToken cancellationToken)
    {
        if (Guard.AdminWithMfa(user, out _) is { } denied)
        {
            return Guard.Fail<AdminReviewPage>(denied);
        }

        var (p, size) = AdminGuard.Paging(page, pageSize);
        var (items, total) = await store.ListReviewsAsync(new AdminReviewQuery(filter, AdminGuard.Search(search), (p - 1) * size, size), cancellationToken);
        return Result.Ok(new AdminReviewPage(items, total, p, size));
    }

    public async Task<Result<AdminReviewRecord>> HideAsync(Guid reviewId, HideReviewRequest request, CancellationToken cancellationToken)
    {
        if (Guard.AdminWithMfa(user, out var adminId) is { } denied)
        {
            return Guard.Fail<AdminReviewRecord>(denied);
        }

        var reason = request.Reason?.Trim();
        if (reason is null || reason.Length < MinReasonLength || reason.Length > MaxReasonLength)
        {
            return Result.Fail<AdminReviewRecord>(ErrorKind.Validation, "review.hide_reason", $"Say why in {MinReasonLength} to {MaxReasonLength} characters: the reason is kept.");
        }

        var review = await store.FindReviewAsync(reviewId, cancellationToken);
        if (review is null)
        {
            return Guard.NotFound<AdminReviewRecord>("review");
        }

        if (review.Hidden)
        {
            return Result.Ok(review);
        }

        await store.SetReviewHiddenAsync(review.Id, reason, adminId, clock.UtcNow, cancellationToken);
        await audit.RecordAsync(adminId, "review.hidden", "review", review.Id, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await alerts.ReportAsync(review.AuthorId, ReportAlert.ReviewHidden, review.BookingCode, review.BookingId, cancellationToken);
        return Result.Ok((await store.FindReviewAsync(review.Id, cancellationToken))!);
    }

    public async Task<Result<AdminReviewRecord>> ShowAsync(Guid reviewId, CancellationToken cancellationToken)
    {
        if (Guard.AdminWithMfa(user, out var adminId) is { } denied)
        {
            return Guard.Fail<AdminReviewRecord>(denied);
        }

        var review = await store.FindReviewAsync(reviewId, cancellationToken);
        if (review is null)
        {
            return Guard.NotFound<AdminReviewRecord>("review");
        }

        if (!review.Hidden)
        {
            return Result.Ok(review);
        }

        await store.SetReviewHiddenAsync(review.Id, null, adminId, clock.UtcNow, cancellationToken);
        await audit.RecordAsync(adminId, "review.shown", "review", review.Id, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Ok((await store.FindReviewAsync(review.Id, cancellationToken))!);
    }
}
