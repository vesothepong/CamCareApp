namespace CamCare.Application.Features.Trust;

public enum PhotoKind { Profile, Work }

/// <summary>Why someone reports the other side of a booking, or a review of their work.</summary>
public enum ReportReason { NoShow, Late, Rude, Unsafe, UnfairPrice, PayOutside, FakeReview, AbusiveReview, Other }

public enum ReportStatus { Open, Closed }

/// <summary>What the admin did about a report.</summary>
public enum ReportOutcome { NoAction, Warned, Suspended, ReviewHidden }

/// <summary>A provider's photo: their profile picture, or a photo of past work. The file lives in storage under <see cref="FileKey"/>.</summary>
public sealed record ProviderPhoto(Guid Id, Guid ProviderId, PhotoKind Kind, string FileKey, string MimeType, int SizeBytes, string? Caption, DateTimeOffset CreatedAt);

public sealed record NewReport(Guid ReporterId, Guid ReportedUserId, Guid BookingId, Guid? ReviewId, ReportReason Reason, string? Details, DateTimeOffset CreatedAt);

/// <summary>A report as the person who made it sees it: what they reported and whether it is still being looked at. Never the outcome's detail.</summary>
public sealed record MyReportView(Guid Id, Guid BookingId, string BookingCode, Guid? ReviewId, ReportReason Reason, ReportStatus Status, DateTimeOffset CreatedAt, DateTimeOffset? ClosedAt);

/// <summary>Everything an admin needs to decide a report, including how often the reported person was reported before.</summary>
public sealed record AdminReportRecord(
    Guid Id,
    ReportReason Reason,
    string? Details,
    ReportStatus Status,
    ReportOutcome? Outcome,
    string? DecisionNote,
    DateTimeOffset CreatedAt,
    DateTimeOffset? DecidedAt,
    Guid BookingId,
    string BookingCode,
    Guid ReporterId,
    string ReporterName,
    bool ReporterIsProvider,
    Guid ReportedUserId,
    string ReportedName,
    string ReportedStatus,
    Guid? ReviewId,
    int? ReviewRating,
    string? ReviewComment,
    bool? ReviewHidden,
    int OtherReportsAgainst,
    int ActionsAgainst);

public sealed record AdminReportQuery(ReportStatus? Status, string? Search, int Skip, int Take);

public enum ReviewFilter { All, Visible, Hidden, Reported }

/// <summary>A review as the admin sees it: the full author name and why it is hidden, if it is.</summary>
public sealed record AdminReviewRecord(
    Guid Id,
    int Rating,
    string? Comment,
    DateTimeOffset CreatedAt,
    Guid AuthorId,
    string AuthorName,
    Guid ProviderId,
    string ProviderName,
    Guid BookingId,
    string BookingCode,
    bool Hidden,
    string? HiddenReason,
    DateTimeOffset? HiddenAt,
    int OpenReports)
{
    public IReadOnlyList<Reviews.ReviewReason> Reasons { get; init; } = [];
}

public sealed record AdminReviewQuery(ReviewFilter Filter, string? Search, int Skip, int Take);

/// <summary>Photos, reports and review moderation. Reads and writes go straight to the database (no change tracking).</summary>
public interface ITrustStore
{
    Task<IReadOnlyList<ProviderPhoto>> ListPhotosAsync(IReadOnlyCollection<Guid> providerIds, PhotoKind? kind, CancellationToken cancellationToken);

    Task<ProviderPhoto?> FindPhotoAsync(Guid photoId, CancellationToken cancellationToken);

    /// <summary>Adds a photo. A new profile photo replaces the old one, whose file key is returned so the file can be removed.</summary>
    Task<string?> AddPhotoAsync(ProviderPhoto photo, CancellationToken cancellationToken);

    Task DeletePhotoAsync(Guid photoId, CancellationToken cancellationToken);

    /// <summary>Saves a report and returns its id; null when the reporter already has an open report on this booking (and review).</summary>
    Task<Guid?> AddReportAsync(NewReport report, CancellationToken cancellationToken);

    Task<int> CountReportsSinceAsync(Guid reporterId, DateTimeOffset since, CancellationToken cancellationToken);

    Task<IReadOnlyList<MyReportView>> ListMyReportsAsync(Guid reporterId, int take, CancellationToken cancellationToken);

    /// <summary>Reports for the admin: open ones first, safety reports first among them, then the oldest first.</summary>
    Task<(IReadOnlyList<AdminReportRecord> Items, int Total)> ListReportsAsync(AdminReportQuery query, CancellationToken cancellationToken);

    Task<AdminReportRecord?> FindReportAsync(Guid reportId, CancellationToken cancellationToken);

    /// <summary>Closes an open report. False when it was already closed (another admin got there first).</summary>
    Task<bool> CloseReportAsync(Guid reportId, ReportOutcome outcome, string note, Guid adminId, DateTimeOffset now, CancellationToken cancellationToken);

    Task<int> CountOpenReportsAsync(CancellationToken cancellationToken);

    Task<(IReadOnlyList<AdminReviewRecord> Items, int Total)> ListReviewsAsync(AdminReviewQuery query, CancellationToken cancellationToken);

    Task<AdminReviewRecord?> FindReviewAsync(Guid reviewId, CancellationToken cancellationToken);

    /// <summary>Hides a review with a reason, or shows it again (reason null). The database refreshes the provider's rating.</summary>
    Task SetReviewHiddenAsync(Guid reviewId, string? reason, Guid adminId, DateTimeOffset now, CancellationToken cancellationToken);
}
