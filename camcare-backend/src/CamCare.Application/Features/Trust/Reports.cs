using CamCare.Application.Abstractions;
using CamCare.Application.Common;
using CamCare.Application.Features.Admin;
using CamCare.Application.Features.Alerts;
using CamCare.Application.Features.Marketplace;

namespace CamCare.Application.Features.Trust;

/// <summary>A report about a booking (bookingId), or about a review (reviewId: its booking is found from the review).</summary>
public sealed record ReportRequest(Guid? BookingId, Guid? ReviewId, ReportReason Reason, string? Details);

public sealed record ReportDecision(ReportOutcome Outcome, string? Note);

public sealed record AdminReportPage(IReadOnlyList<AdminReportRecord> Items, int Total, int Page, int PageSize);

/// <summary>
/// Either side of a booking reports the other: a customer reports a provider who did not come or asked to be paid outside
/// the app, a provider reports a customer who was abusive or not home. A provider can also report a review of their work.
/// Reports are about behaviour; a problem with the job or the money stays a dispute (<c>/bookings/{id}/report</c>).
/// The reported person is never told who reported them or what was written.
/// </summary>
public sealed class ReportHandler(ICurrentUser user, IBookingRepository bookings, ITrustStore store, IAlerts alerts, IClock clock)
{
    public const int MaxDetailsLength = 1000;
    public const int MinOtherDetails = 10;

    /// <summary>Reports one person can make in a day. Enough for real problems, not enough to flood the admins.</summary>
    public const int DailyLimit = 5;

    public static readonly IReadOnlySet<ReportReason> CustomerReasons = new HashSet<ReportReason>
    {
        ReportReason.NoShow, ReportReason.Late, ReportReason.Rude, ReportReason.Unsafe, ReportReason.UnfairPrice, ReportReason.PayOutside, ReportReason.Other,
    };

    public static readonly IReadOnlySet<ReportReason> ProviderReasons = new HashSet<ReportReason>
    {
        ReportReason.NoShow, ReportReason.Late, ReportReason.Rude, ReportReason.Unsafe, ReportReason.PayOutside, ReportReason.Other,
    };

    public static readonly IReadOnlySet<ReportReason> ReviewReasons = new HashSet<ReportReason>
    {
        ReportReason.FakeReview, ReportReason.AbusiveReview, ReportReason.Other,
    };

    public async Task<Result<MyReportView>> FileAsync(ReportRequest request, CancellationToken cancellationToken)
    {
        if (Guard.SignedIn(user, out var reporterId) is { } signedOut)
        {
            return Guard.Fail<MyReportView>(signedOut);
        }

        var details = string.IsNullOrWhiteSpace(request.Details) ? null : request.Details.Trim();
        if (details is { Length: > MaxDetailsLength })
        {
            return Result.Fail<MyReportView>(ErrorKind.Validation, "report.details", $"Keep the details to {MaxDetailsLength} characters or fewer.");
        }

        if (request.Reason == ReportReason.Other && (details is null || details.Length < MinOtherDetails))
        {
            return Result.Fail<MyReportView>(ErrorKind.Validation, "report.details", "Tell us in a sentence what happened.");
        }

        AdminReviewRecord? review = null;
        if (request.ReviewId is { } reviewId)
        {
            review = await store.FindReviewAsync(reviewId, cancellationToken);
            if (review is null || review.ProviderId != reporterId || review.Hidden || (request.BookingId is { } given && given != review.BookingId))
            {
                return Guard.NotFound<MyReportView>("review");
            }
        }
        else if (request.BookingId is null)
        {
            return Result.Fail<MyReportView>(ErrorKind.Validation, "report.subject", "Say which booking or review the report is about.");
        }

        var booking = await bookings.FindAsync(review?.BookingId ?? request.BookingId!.Value, cancellationToken);
        if (booking is null || (booking.CustomerId != reporterId && booking.ProviderId != reporterId))
        {
            return Guard.NotFound<MyReportView>("booking");
        }

        Guid reportedId;
        if (review is not null)
        {
            if (!ReviewReasons.Contains(request.Reason))
            {
                return Result.Fail<MyReportView>(ErrorKind.Validation, "report.reason", "Choose why this review breaks the rules.");
            }

            reportedId = review.AuthorId;
        }
        else
        {
            var isCustomer = booking.CustomerId == reporterId;
            if (!(isCustomer ? CustomerReasons : ProviderReasons).Contains(request.Reason))
            {
                return Result.Fail<MyReportView>(ErrorKind.Validation, "report.reason", "Choose one of the listed reasons.");
            }

            reportedId = isCustomer ? booking.ProviderId : booking.CustomerId;
        }

        var now = clock.UtcNow;
        if (await store.CountReportsSinceAsync(reporterId, now.AddDays(-1), cancellationToken) >= DailyLimit)
        {
            return Result.Fail<MyReportView>(ErrorKind.TooManyRequests, "report.limit", "You have sent several reports today. Contact CamCare support if it is urgent.");
        }

        var report = new NewReport(reporterId, reportedId, booking.Id, request.ReviewId, request.Reason, details, now);
        if (await store.AddReportAsync(report, cancellationToken) is not { } reportId)
        {
            return Result.Fail<MyReportView>(ErrorKind.Conflict, "report.open", "You already reported this. An admin will look at it soon.");
        }

        await alerts.ReportAsync(reporterId, ReportAlert.Received, booking.Code, booking.Id, cancellationToken);
        return Result.Ok(new MyReportView(reportId, booking.Id, booking.Code, request.ReviewId, request.Reason, ReportStatus.Open, now, null));
    }

    public const int MaxListed = 50;

    public async Task<Result<IReadOnlyList<MyReportView>>> MineAsync(CancellationToken cancellationToken)
    {
        if (Guard.SignedIn(user, out var reporterId) is { } signedOut)
        {
            return Guard.Fail<IReadOnlyList<MyReportView>>(signedOut);
        }

        return Result.Ok(await store.ListMyReportsAsync(reporterId, MaxListed, cancellationToken));
    }
}

/// <summary>
/// The admin's report queue. Each report is closed with an outcome and a note (kept for the record):
/// no action, a warning to the reported person, suspending them, or hiding the reported review.
/// The reporter is told the report was looked at; the reported person gets the warning, or nothing.
/// </summary>
public sealed class AdminReportHandler(
    ICurrentUser user,
    ITrustStore store,
    SetUserStatusHandler userStatus,
    IAlerts alerts,
    IAuditLog audit,
    IUnitOfWork unitOfWork,
    IClock clock)
{
    public const int MaxNoteLength = 500;
    public const int MinNoteLength = 3;

    public async Task<Result<AdminReportPage>> ListAsync(ReportStatus? status, string? search, int? page, int? pageSize, CancellationToken cancellationToken)
    {
        if (Guard.AdminWithMfa(user, out _) is { } denied)
        {
            return Guard.Fail<AdminReportPage>(denied);
        }

        var (p, size) = AdminGuard.Paging(page, pageSize);
        var (items, total) = await store.ListReportsAsync(new AdminReportQuery(status, AdminGuard.Search(search), (p - 1) * size, size), cancellationToken);
        return Result.Ok(new AdminReportPage(items, total, p, size));
    }

    public async Task<Result<AdminReportRecord>> DecideAsync(Guid reportId, ReportDecision decision, CancellationToken cancellationToken)
    {
        if (Guard.AdminWithMfa(user, out var adminId) is { } denied)
        {
            return Guard.Fail<AdminReportRecord>(denied);
        }

        var note = decision.Note?.Trim();
        if (note is null || note.Length < MinNoteLength || note.Length > MaxNoteLength)
        {
            return Result.Fail<AdminReportRecord>(ErrorKind.Validation, "report.note", $"Write a note of {MinNoteLength} to {MaxNoteLength} characters: it is kept with the decision.");
        }

        var report = await store.FindReportAsync(reportId, cancellationToken);
        if (report is null)
        {
            return Guard.NotFound<AdminReportRecord>("report");
        }

        if (report.Status == ReportStatus.Closed)
        {
            return Result.Fail<AdminReportRecord>(ErrorKind.Conflict, "report.closed", "This report is already closed.");
        }

        if (decision.Outcome == ReportOutcome.ReviewHidden && report.ReviewId is null)
        {
            return Result.Fail<AdminReportRecord>(ErrorKind.Validation, "report.outcome", "Only a report about a review can hide a review.");
        }

        var now = clock.UtcNow;

        // The action first, then the report is closed: if closing fails, the admin can decide again and the action is not repeated.
        if (decision.Outcome == ReportOutcome.Suspended)
        {
            var suspended = await userStatus.HandleAsync(report.ReportedUserId, suspend: true, cancellationToken);
            if (!suspended.IsSuccess)
            {
                return Guard.Fail<AdminReportRecord>(suspended.Failure!);
            }
        }

        if (decision.Outcome == ReportOutcome.ReviewHidden && report.ReviewHidden != true)
        {
            await store.SetReviewHiddenAsync(report.ReviewId!.Value, note, adminId, now, cancellationToken);
        }

        if (!await store.CloseReportAsync(report.Id, decision.Outcome, note, adminId, now, cancellationToken))
        {
            return Result.Fail<AdminReportRecord>(ErrorKind.Conflict, "report.closed", "This report is already closed.");
        }

        await audit.RecordAsync(adminId, "report.closed." + OutcomeName(decision.Outcome), "report", report.Id, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        switch (decision.Outcome)
        {
            case ReportOutcome.Warned:
                await alerts.ReportAsync(report.ReportedUserId, ReportAlert.Warning, report.BookingCode, report.BookingId, cancellationToken);
                break;
            case ReportOutcome.ReviewHidden when report.ReviewHidden != true:
                await alerts.ReportAsync(report.ReportedUserId, ReportAlert.ReviewHidden, report.BookingCode, report.BookingId, cancellationToken);
                break;
        }

        await alerts.ReportAsync(
            report.ReporterId,
            decision.Outcome == ReportOutcome.NoAction ? ReportAlert.NoAction : ReportAlert.ActionTaken,
            report.BookingCode,
            report.BookingId,
            cancellationToken);

        return Result.Ok((await store.FindReportAsync(report.Id, cancellationToken))!);
    }

    public static string OutcomeName(ReportOutcome outcome) => outcome switch
    {
        ReportOutcome.NoAction => "no_action",
        ReportOutcome.Warned => "warned",
        ReportOutcome.Suspended => "suspended",
        _ => "review_hidden",
    };
}
