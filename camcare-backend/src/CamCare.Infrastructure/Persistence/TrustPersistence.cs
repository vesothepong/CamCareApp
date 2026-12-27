using Microsoft.EntityFrameworkCore;
using CamCare.Application.Features.Trust;

namespace CamCare.Infrastructure.Persistence;

/// <summary>
/// Provider photos, reports and review moderation, in SQL. The database keeps the rules too: one profile photo,
/// at most 8 work photos, one open report per person per booking, and a reason for every hidden review.
/// </summary>
internal sealed class TrustStore(AppDbContext db) : ITrustStore
{
    // ---------- Photos ----------
    public async Task<IReadOnlyList<ProviderPhoto>> ListPhotosAsync(IReadOnlyCollection<Guid> providerIds, PhotoKind? kind, CancellationToken cancellationToken)
    {
        if (providerIds.Count == 0)
        {
            return [];
        }

        var ids = providerIds.Distinct().ToArray();
        var kindText = kind is null ? null : KindText(kind.Value);
        var rows = await db.Database.SqlQuery<PhotoRow>($"""
            SELECT id AS "Id", provider_id AS "ProviderId", kind AS "Kind", file_key AS "FileKey", mime_type AS "MimeType",
                   size_bytes AS "SizeBytes", caption AS "Caption", created_at AS "CreatedAt"
            FROM provider_photos
            WHERE provider_id = ANY({ids}) AND ({kindText}::text IS NULL OR kind = {kindText}::text)
            ORDER BY provider_id, created_at, id
            """).ToListAsync(cancellationToken);
        return rows.Select(ToPhoto).ToList();
    }

    public async Task<ProviderPhoto?> FindPhotoAsync(Guid photoId, CancellationToken cancellationToken)
    {
        var rows = await db.Database.SqlQuery<PhotoRow>($"""
            SELECT id AS "Id", provider_id AS "ProviderId", kind AS "Kind", file_key AS "FileKey", mime_type AS "MimeType",
                   size_bytes AS "SizeBytes", caption AS "Caption", created_at AS "CreatedAt"
            FROM provider_photos WHERE id = {photoId}
            """).ToListAsync(cancellationToken);
        return rows.Count == 0 ? null : ToPhoto(rows[0]);
    }

    public async Task<string?> AddPhotoAsync(ProviderPhoto photo, CancellationToken cancellationToken)
    {
        var at = photo.CreatedAt.ToUniversalTime();
        var kind = KindText(photo.Kind);

        // One statement: a new profile photo takes the old one's place (the partial unique index), and the old file's key comes back.
        var old = await db.Database.SqlQuery<string?>($"""
            WITH old AS (SELECT file_key FROM provider_photos WHERE provider_id = {photo.ProviderId} AND kind = 'profile' AND {kind}::text = 'profile'),
            up AS (
              INSERT INTO provider_photos (id, provider_id, kind, file_key, mime_type, size_bytes, caption, created_at)
              VALUES ({photo.Id}, {photo.ProviderId}, {kind}::text, {photo.FileKey}, {photo.MimeType}, {photo.SizeBytes}, {photo.Caption}::text, {at})
              ON CONFLICT (provider_id) WHERE kind = 'profile'
              DO UPDATE SET id = EXCLUDED.id, file_key = EXCLUDED.file_key, mime_type = EXCLUDED.mime_type,
                            size_bytes = EXCLUDED.size_bytes, caption = NULL, created_at = EXCLUDED.created_at
              RETURNING id)
            SELECT (SELECT file_key FROM old) AS "Value" FROM up
            """).ToListAsync(cancellationToken);
        return old is [var key, ..] ? key : null;
    }

    public Task DeletePhotoAsync(Guid photoId, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync($"DELETE FROM provider_photos WHERE id = {photoId}", cancellationToken);

    // ---------- Reports ----------
    public async Task<Guid?> AddReportAsync(NewReport report, CancellationToken cancellationToken)
    {
        var at = report.CreatedAt.ToUniversalTime();
        var reason = ReasonText(report.Reason);
        var ids = await db.Database.SqlQuery<Guid>($"""
            INSERT INTO reports (reporter_id, reported_user_id, booking_id, review_id, reason, details, created_at)
            VALUES ({report.ReporterId}, {report.ReportedUserId}, {report.BookingId}, {report.ReviewId}::uuid, {reason}, {report.Details}::text, {at})
            ON CONFLICT DO NOTHING
            RETURNING id AS "Value"
            """).ToListAsync(cancellationToken);
        return ids is [var id, ..] ? id : null;
    }

    public Task<int> CountReportsSinceAsync(Guid reporterId, DateTimeOffset since, CancellationToken cancellationToken)
    {
        var from = since.ToUniversalTime();
        return db.Database.SqlQuery<int>($"""
            SELECT count(*)::int AS "Value" FROM reports WHERE reporter_id = {reporterId} AND created_at >= {from}
            """).SingleAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<MyReportView>> ListMyReportsAsync(Guid reporterId, int take, CancellationToken cancellationToken)
    {
        var rows = await db.Database.SqlQuery<MyReportRow>($"""
            SELECT r.id AS "Id", r.booking_id AS "BookingId", b.code AS "BookingCode", r.review_id AS "ReviewId", r.reason AS "Reason",
                   r.status AS "Status", r.created_at AS "CreatedAt", r.decided_at AS "ClosedAt"
            FROM reports r JOIN bookings b ON b.id = r.booking_id
            WHERE r.reporter_id = {reporterId}
            ORDER BY r.created_at DESC, r.id
            LIMIT {take}
            """).ToListAsync(cancellationToken);
        return rows.Select(r => new MyReportView(r.Id, r.BookingId, r.BookingCode, r.ReviewId, ParseReason(r.Reason),
            r.Status == "open" ? ReportStatus.Open : ReportStatus.Closed, r.CreatedAt, r.ClosedAt)).ToList();
    }

    public async Task<(IReadOnlyList<AdminReportRecord> Items, int Total)> ListReportsAsync(AdminReportQuery query, CancellationToken cancellationToken)
    {
        var status = query.Status switch { ReportStatus.Open => "open", ReportStatus.Closed => "closed", _ => null };
        var like = Like(query.Search);
        var total = await db.Database.SqlQuery<int>($"""
            SELECT count(*)::int AS "Value"
            FROM reports r JOIN bookings b ON b.id = r.booking_id JOIN users ru ON ru.id = r.reporter_id JOIN users tu ON tu.id = r.reported_user_id
            LEFT JOIN provider_profiles tp ON tp.user_id = r.reported_user_id
            WHERE ({status}::text IS NULL OR r.status = {status}::text)
              AND ({like}::text IS NULL OR b.code ILIKE {like}::text OR ru.display_name ILIKE {like}::text
                   OR tu.display_name ILIKE {like}::text OR tp.business_name ILIKE {like}::text)
            """).SingleAsync(cancellationToken);
        if (total == 0)
        {
            return ([], 0);
        }

        var rows = await ReportRowsAsync(null, status, like, query.Skip, query.Take, cancellationToken);
        return (rows, total);
    }

    public async Task<AdminReportRecord?> FindReportAsync(Guid reportId, CancellationToken cancellationToken) =>
        (await ReportRowsAsync(reportId, null, null, 0, 1, cancellationToken)) is [var report, ..] ? report : null;

    public async Task<bool> CloseReportAsync(Guid reportId, ReportOutcome outcome, string note, Guid adminId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var at = now.ToUniversalTime();
        var text = OutcomeText(outcome);
        var changed = await db.Database.ExecuteSqlAsync($"""
            UPDATE reports SET status = 'closed', outcome = {text}, decision_note = {note}, decided_by = {adminId}, decided_at = {at}
            WHERE id = {reportId} AND status = 'open'
            """, cancellationToken);
        return changed == 1;
    }

    public Task<int> CountOpenReportsAsync(CancellationToken cancellationToken) =>
        db.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM reports WHERE status = 'open'""").SingleAsync(cancellationToken);

    private async Task<IReadOnlyList<AdminReportRecord>> ReportRowsAsync(Guid? id, string? status, string? like, int skip, int take, CancellationToken cancellationToken)
    {
        // Open reports first, safety worries first among them, then the longest waiting; closed ones newest decision first.
        var rows = await db.Database.SqlQuery<ReportRow>($"""
            SELECT r.id AS "Id", r.reason AS "Reason", r.details AS "Details", r.status AS "Status", r.outcome AS "Outcome",
                   r.decision_note AS "DecisionNote", r.created_at AS "CreatedAt", r.decided_at AS "DecidedAt",
                   r.booking_id AS "BookingId", b.code AS "BookingCode",
                   r.reporter_id AS "ReporterId", COALESCE(rp.business_name, ru.display_name) AS "ReporterName",
                   (b.provider_id = r.reporter_id) AS "ReporterIsProvider",
                   r.reported_user_id AS "ReportedUserId", COALESCE(tp.business_name, tu.display_name) AS "ReportedName", tu.status AS "ReportedStatus",
                   r.review_id AS "ReviewId", rv.rating::int AS "ReviewRating", rv.comment AS "ReviewComment", rv.is_hidden AS "ReviewHidden",
                   (SELECT count(*)::int FROM reports o WHERE o.reported_user_id = r.reported_user_id AND o.id <> r.id) AS "OtherReportsAgainst",
                   (SELECT count(*)::int FROM reports o WHERE o.reported_user_id = r.reported_user_id
                      AND o.outcome IN ('warned', 'suspended', 'review_hidden')) AS "ActionsAgainst"
            FROM reports r
            JOIN bookings b ON b.id = r.booking_id
            JOIN users ru ON ru.id = r.reporter_id
            JOIN users tu ON tu.id = r.reported_user_id
            LEFT JOIN provider_profiles rp ON rp.user_id = r.reporter_id AND b.provider_id = r.reporter_id
            LEFT JOIN provider_profiles tp ON tp.user_id = r.reported_user_id AND b.provider_id = r.reported_user_id
            LEFT JOIN reviews rv ON rv.id = r.review_id
            WHERE ({id}::uuid IS NULL OR r.id = {id}::uuid)
              AND ({status}::text IS NULL OR r.status = {status}::text)
              AND ({like}::text IS NULL OR b.code ILIKE {like}::text OR ru.display_name ILIKE {like}::text
                   OR tu.display_name ILIKE {like}::text OR tp.business_name ILIKE {like}::text)
            ORDER BY (r.status = 'open') DESC, (r.status = 'open' AND r.reason = 'unsafe') DESC,
                     CASE WHEN r.status = 'open' THEN r.created_at END ASC, r.decided_at DESC NULLS LAST, r.id
            LIMIT {take} OFFSET {skip}
            """).ToListAsync(cancellationToken);

        return rows.Select(r => new AdminReportRecord(
            r.Id, ParseReason(r.Reason), r.Details, r.Status == "open" ? ReportStatus.Open : ReportStatus.Closed,
            r.Outcome is null ? null : ParseOutcome(r.Outcome), r.DecisionNote, r.CreatedAt, r.DecidedAt, r.BookingId, r.BookingCode,
            r.ReporterId, r.ReporterName, r.ReporterIsProvider, r.ReportedUserId, r.ReportedName, r.ReportedStatus,
            r.ReviewId, r.ReviewRating, r.ReviewComment, r.ReviewHidden, r.OtherReportsAgainst, r.ActionsAgainst)).ToList();
    }

    // ---------- Reviews ----------
    public async Task<(IReadOnlyList<AdminReviewRecord> Items, int Total)> ListReviewsAsync(AdminReviewQuery query, CancellationToken cancellationToken)
    {
        var filter = query.Filter switch
        {
            ReviewFilter.Visible => "visible",
            ReviewFilter.Hidden => "hidden",
            ReviewFilter.Reported => "reported",
            _ => null,
        };
        var like = Like(query.Search);
        var total = await db.Database.SqlQuery<int>($"""
            SELECT count(*)::int AS "Value"
            FROM reviews rv JOIN bookings b ON b.id = rv.booking_id JOIN users u ON u.id = rv.customer_id
            JOIN provider_profiles p ON p.user_id = rv.provider_id
            WHERE ({filter}::text IS NULL
                   OR ({filter}::text = 'visible' AND NOT rv.is_hidden)
                   OR ({filter}::text = 'hidden' AND rv.is_hidden)
                   OR ({filter}::text = 'reported' AND EXISTS (SELECT 1 FROM reports o WHERE o.review_id = rv.id AND o.status = 'open')))
              AND ({like}::text IS NULL OR b.code ILIKE {like}::text OR u.display_name ILIKE {like}::text
                   OR p.business_name ILIKE {like}::text OR rv.comment ILIKE {like}::text)
            """).SingleAsync(cancellationToken);
        if (total == 0)
        {
            return ([], 0);
        }

        return (await ReviewRowsAsync(null, filter, like, query.Skip, query.Take, cancellationToken), total);
    }

    public async Task<AdminReviewRecord?> FindReviewAsync(Guid reviewId, CancellationToken cancellationToken) =>
        (await ReviewRowsAsync(reviewId, null, null, 0, 1, cancellationToken)) is [var review, ..] ? review : null;

    public Task SetReviewHiddenAsync(Guid reviewId, string? reason, Guid adminId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var at = now.ToUniversalTime();
        return reason is null
            ? db.Database.ExecuteSqlAsync($"""
                UPDATE reviews SET is_hidden = false, hidden_reason = NULL, hidden_by = NULL, hidden_at = NULL WHERE id = {reviewId}
                """, cancellationToken)
            : db.Database.ExecuteSqlAsync($"""
                UPDATE reviews SET is_hidden = true, hidden_reason = {reason}, hidden_by = {adminId}, hidden_at = {at} WHERE id = {reviewId}
                """, cancellationToken);
    }

    private async Task<IReadOnlyList<AdminReviewRecord>> ReviewRowsAsync(Guid? id, string? filter, string? like, int skip, int take, CancellationToken cancellationToken)
    {
        var rows = await db.Database.SqlQuery<AdminReviewRow>($"""
            SELECT rv.id AS "Id", rv.rating::int AS "Rating", rv.comment AS "Comment", rv.created_at AS "CreatedAt", rv.reasons AS "Reasons",
                   rv.customer_id AS "AuthorId", u.display_name AS "AuthorName", rv.provider_id AS "ProviderId", p.business_name AS "ProviderName",
                   rv.booking_id AS "BookingId", b.code AS "BookingCode", rv.is_hidden AS "Hidden", rv.hidden_reason AS "HiddenReason",
                   rv.hidden_at AS "HiddenAt",
                   (SELECT count(*)::int FROM reports o WHERE o.review_id = rv.id AND o.status = 'open') AS "OpenReports"
            FROM reviews rv
            JOIN bookings b ON b.id = rv.booking_id
            JOIN users u ON u.id = rv.customer_id
            JOIN provider_profiles p ON p.user_id = rv.provider_id
            WHERE ({id}::uuid IS NULL OR rv.id = {id}::uuid)
              AND ({filter}::text IS NULL
                   OR ({filter}::text = 'visible' AND NOT rv.is_hidden)
                   OR ({filter}::text = 'hidden' AND rv.is_hidden)
                   OR ({filter}::text = 'reported' AND EXISTS (SELECT 1 FROM reports o WHERE o.review_id = rv.id AND o.status = 'open')))
              AND ({like}::text IS NULL OR b.code ILIKE {like}::text OR u.display_name ILIKE {like}::text
                   OR p.business_name ILIKE {like}::text OR rv.comment ILIKE {like}::text)
            ORDER BY rv.created_at DESC, rv.id
            LIMIT {take} OFFSET {skip}
            """).ToListAsync(cancellationToken);

        return rows.Select(r => new AdminReviewRecord(r.Id, r.Rating, r.Comment, r.CreatedAt, r.AuthorId, r.AuthorName, r.ProviderId, r.ProviderName,
            r.BookingId, r.BookingCode, r.Hidden, r.HiddenReason, r.HiddenAt, r.OpenReports)
        {
            Reasons = ReviewReasons.Read(r.Reasons),
        }).ToList();
    }

    // ---------- Text forms, as the database stores them ----------
    internal static string KindText(PhotoKind kind) => kind == PhotoKind.Profile ? "profile" : "work";

    internal static string ReasonText(ReportReason reason) => reason switch
    {
        ReportReason.NoShow => "no_show",
        ReportReason.Late => "late",
        ReportReason.Rude => "rude",
        ReportReason.Unsafe => "unsafe",
        ReportReason.UnfairPrice => "unfair_price",
        ReportReason.PayOutside => "pay_outside",
        ReportReason.FakeReview => "fake_review",
        ReportReason.AbusiveReview => "abusive_review",
        _ => "other",
    };

    internal static ReportReason ParseReason(string text) =>
        Enum.GetValues<ReportReason>().FirstOrDefault(r => ReasonText(r) == text, ReportReason.Other);

    internal static string OutcomeText(ReportOutcome outcome) => AdminReportHandler.OutcomeName(outcome);

    internal static ReportOutcome ParseOutcome(string text) =>
        Enum.GetValues<ReportOutcome>().First(o => OutcomeText(o) == text);

    private static string? Like(string? search) => search is null
        ? null
        : "%" + search.Replace(@"\", @"\\", StringComparison.Ordinal).Replace("%", @"\%", StringComparison.Ordinal).Replace("_", @"\_", StringComparison.Ordinal) + "%";

    private static ProviderPhoto ToPhoto(PhotoRow r) =>
        new(r.Id, r.ProviderId, r.Kind == "profile" ? PhotoKind.Profile : PhotoKind.Work, r.FileKey, r.MimeType, r.SizeBytes, r.Caption, r.CreatedAt);
}

internal sealed class PhotoRow
{
    public Guid Id { get; set; }

    public Guid ProviderId { get; set; }

    public string Kind { get; set; } = null!;

    public string FileKey { get; set; } = null!;

    public string MimeType { get; set; } = null!;

    public int SizeBytes { get; set; }

    public string? Caption { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

internal sealed class MyReportRow
{
    public Guid Id { get; set; }

    public Guid BookingId { get; set; }

    public string BookingCode { get; set; } = null!;

    public Guid? ReviewId { get; set; }

    public string Reason { get; set; } = null!;

    public string Status { get; set; } = null!;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? ClosedAt { get; set; }
}

internal sealed class ReportRow
{
    public Guid Id { get; set; }

    public string Reason { get; set; } = null!;

    public string? Details { get; set; }

    public string Status { get; set; } = null!;

    public string? Outcome { get; set; }

    public string? DecisionNote { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? DecidedAt { get; set; }

    public Guid BookingId { get; set; }

    public string BookingCode { get; set; } = null!;

    public Guid ReporterId { get; set; }

    public string ReporterName { get; set; } = null!;

    public bool ReporterIsProvider { get; set; }

    public Guid ReportedUserId { get; set; }

    public string ReportedName { get; set; } = null!;

    public string ReportedStatus { get; set; } = null!;

    public Guid? ReviewId { get; set; }

    public int? ReviewRating { get; set; }

    public string? ReviewComment { get; set; }

    public bool? ReviewHidden { get; set; }

    public int OtherReportsAgainst { get; set; }

    public int ActionsAgainst { get; set; }
}

internal sealed class AdminReviewRow
{
    public string[] Reasons { get; set; } = [];

    public Guid Id { get; set; }

    public int Rating { get; set; }

    public string? Comment { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Guid AuthorId { get; set; }

    public string AuthorName { get; set; } = null!;

    public Guid ProviderId { get; set; }

    public string ProviderName { get; set; } = null!;

    public Guid BookingId { get; set; }

    public string BookingCode { get; set; } = null!;

    public bool Hidden { get; set; }

    public string? HiddenReason { get; set; }

    public DateTimeOffset? HiddenAt { get; set; }

    public int OpenReports { get; set; }
}
