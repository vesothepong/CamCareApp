using CamCare.Application.Features.MoneySafety;
using CamCare.Application.Features.Trust;
using Microsoft.EntityFrameworkCore;

namespace CamCare.Infrastructure.Persistence;

/// <summary>Marks that count, the pause, warning signs and receipts, in SQL (migration 026).</summary>
internal sealed class ProviderCheckStore(AppDbContext db) : IProviderCheckStore
{
    public async Task<bool> PauseIfNeededAsync(Guid providerId, int limit, DateTimeOffset since, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var from = since.ToUniversalTime();

        // Locked first: of two marks given at the same moment, the second one waits and then counts the first. NO KEY, because
        // saving a mark already holds a KEY SHARE lock on this row; a plain FOR UPDATE would make the two wait for each other.
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM provider_profiles WHERE user_id = {providerId} FOR NO KEY UPDATE", cancellationToken);
        return await db.Database.ExecuteSqlAsync($"""
            UPDATE provider_profiles SET paused_at = {now.ToUniversalTime()}
            WHERE user_id = {providerId} AND paused_at IS NULL
              AND (SELECT coalesce(sum(m.points), 0) FROM provider_marks m
                   WHERE m.provider_id = {providerId} AND m.created_at >= {from}
                     AND m.created_at > coalesce((SELECT max(c.created_at) FROM provider_checks c WHERE c.provider_id = {providerId}), '-infinity')) >= {limit}
            """, cancellationToken) == 1;
    }

    public Task<bool> IsPausedAsync(Guid providerId, CancellationToken cancellationToken) =>
        db.Database.SqlQuery<bool>($"""
            SELECT EXISTS (SELECT 1 FROM provider_profiles WHERE user_id = {providerId} AND paused_at IS NOT NULL) AS "Value"
            """).SingleAsync(cancellationToken);

    public async Task<IReadOnlyList<ProviderMark>> ListMarksAsync(Guid providerId, DateTimeOffset since, CancellationToken cancellationToken)
    {
        var from = since.ToUniversalTime();
        var rows = await db.Database.SqlQuery<MarkRow>($"""
            SELECT b.id AS "BookingId", b.code AS "BookingCode", m.reason AS "Reason", m.points::int AS "Points", m.created_at AS "CreatedAt",
                   CASE WHEN m.reason = 'cant_do' THEN b.cancel_reason ELSE coalesce(d.admin_note, d.reason) END AS "Details"
            FROM provider_marks m JOIN bookings b ON b.id = m.booking_id LEFT JOIN disputes d ON d.id = m.dispute_id
            WHERE m.provider_id = {providerId} AND m.created_at >= {from}
              AND m.created_at > coalesce((SELECT max(c.created_at) FROM provider_checks c WHERE c.provider_id = {providerId}), '-infinity')
            ORDER BY m.created_at DESC
            """).ToListAsync(cancellationToken);
        return rows.Select(r => new ProviderMark(r.BookingId, r.BookingCode, r.Reason switch { "cant_do" => MarkReason.CantDo, "no_show" => MarkReason.NoShow, _ => MarkReason.Decided }, r.Details, r.CreatedAt, r.Points)).ToList();
    }

    public async Task<IReadOnlyList<PausedProvider>> ListPausedAsync(CancellationToken cancellationToken)
    {
        var rows = await db.Database.SqlQuery<PausedRow>($"""
            SELECT user_id AS "ProviderId", business_name AS "BusinessName", paused_at AS "PausedAt"
            FROM provider_profiles WHERE paused_at IS NOT NULL AND status = 'verified' ORDER BY paused_at
            """).ToListAsync(cancellationToken);
        return rows.Select(r => new PausedProvider(r.ProviderId, r.BusinessName, r.PausedAt)).ToList();
    }

    public async Task<IReadOnlyList<ProviderFacts>> ListFactsAsync(DateTimeOffset since, CancellationToken cancellationToken)
    {
        var from = since.ToUniversalTime();
        var rows = await db.Database.SqlQuery<FactsRow>($"""
            WITH counted AS (
              SELECT p.user_id AS id, p.business_name, greatest({from}::timestamptz, coalesce(max(c.created_at), '-infinity')) AS since
              FROM provider_profiles p LEFT JOIN provider_checks c ON c.provider_id = p.user_id
              WHERE p.status = 'verified' GROUP BY p.user_id, p.business_name
            ), recent AS MATERIALIZED (
              SELECT b.id, b.provider_id, b.status::text AS status, b.total, b.currency, b.accepted_version_id
              FROM bookings b JOIN counted n ON n.id = b.provider_id
              WHERE b.status_changed_at > n.since
            ), pays AS (
              SELECT DISTINCT y.booking_id FROM payments y JOIN recent b ON b.id = y.booking_id
              WHERE y.status IN ('succeeded', 'refunded', 'partially_refunded')
            ), quoted AS (
              SELECT b.id, sum(l.amount) AS parts FROM recent b JOIN quotation_line_items l ON l.version_id = b.accepted_version_id
              WHERE l.kind = 'material' GROUP BY b.id
            ), extra AS (
              SELECT b.id, sum(x.parts_amount) AS parts FROM recent b JOIN extra_works x ON x.booking_id = b.id
              WHERE x.status = 'paid' GROUP BY b.id
            ), jobs AS (
              SELECT b.provider_id, b.status, b.total, b.currency, coalesce(q.parts, 0) + coalesce(e.parts, 0) AS parts,
                     y.booking_id IS NOT NULL AS paid, b.accepted_version_id IS NOT NULL AS agreed
              FROM recent b LEFT JOIN pays y ON y.booking_id = b.id LEFT JOIN quoted q ON q.id = b.id LEFT JOIN extra e ON e.id = b.id
            ), sums AS (
              SELECT provider_id,
                     count(*) FILTER (WHERE status = 'completed') AS finished,
                     count(*) FILTER (WHERE status IN ('cancelled', 'refunded', 'expired') AND (paid OR agreed)) AS cancelled,
                     count(*) FILTER (WHERE paid AND currency = 'USD' AND status IN ('paid', 'in_progress', 'awaiting_confirmation', 'completed')) AS paid_jobs,
                     sum(total) FILTER (WHERE paid AND currency = 'USD' AND status IN ('paid', 'in_progress', 'awaiting_confirmation', 'completed')) AS paid_total,
                     sum(parts) FILTER (WHERE paid AND currency = 'USD' AND status IN ('paid', 'in_progress', 'awaiting_confirmation', 'completed')) AS parts_total
              FROM jobs GROUP BY provider_id
            )
            SELECT n.id AS "ProviderId", n.business_name AS "BusinessName", coalesce(s.finished, 0)::int AS "Finished", coalesce(s.cancelled, 0)::int AS "Cancelled",
                   coalesce(s.paid_jobs, 0)::int AS "PaidJobs", coalesce(s.paid_total, 0) AS "PaidTotal", coalesce(s.parts_total, 0) AS "PartsTotal",
                   (SELECT count(*)::int FROM outside_payments o JOIN bookings b ON b.id = o.booking_id WHERE b.provider_id = n.id AND o.paid AND o.created_at > n.since) AS "PaidOutside",
                   (SELECT count(*)::int FROM reviews r WHERE r.provider_id = n.id AND NOT r.is_hidden AND 'price' = ANY (r.reasons) AND r.created_at > n.since) AS "PriceComplaints"
            FROM counted n LEFT JOIN sums s ON s.provider_id = n.id
            """).ToListAsync(cancellationToken);
        return rows.Select(r => new ProviderFacts(r.ProviderId, r.BusinessName, r.Finished, r.Cancelled, r.PaidJobs, r.PaidTotal, r.PartsTotal, r.PaidOutside, r.PriceComplaints)).ToList();
    }

    public async Task<IReadOnlyList<PriceFacts>> ListPricesAsync(DateTimeOffset since, DateTimeOffset othersSince, CancellationToken cancellationToken)
    {
        var from = since.ToUniversalTime();
        var others = othersSince.ToUniversalTime();
        var rows = await db.Database.SqlQuery<PriceRow>($"""
            WITH checked AS (
              SELECT c.provider_id, max(c.created_at) AS at FROM provider_checks c GROUP BY c.provider_id
            ), own AS (
              -- One row per provider and kind of work: what the others did is the whole kind less this row.
              SELECT b.provider_id, s.category_id, b.booking_type, count(*) AS all_jobs, sum(b.total) AS all_total,
                     count(*) FILTER (WHERE b.status_changed_at > greatest({from}::timestamptz, coalesce(k.at, '-infinity'))) AS jobs,
                     avg(b.total) FILTER (WHERE b.status_changed_at > greatest({from}::timestamptz, coalesce(k.at, '-infinity'))) AS average
              FROM bookings b JOIN services s ON s.id = b.service_id LEFT JOIN checked k ON k.provider_id = b.provider_id
              WHERE b.status IN ('paid', 'in_progress', 'awaiting_confirmation', 'completed') AND b.currency = 'USD' AND b.total > 0 AND b.status_changed_at > {others}
              GROUP BY b.provider_id, s.category_id, b.booking_type
            ), kinds AS (
              SELECT category_id, booking_type, sum(all_jobs) AS jobs, sum(all_total) AS total, count(*) AS providers FROM own GROUP BY category_id, booking_type
            )
            SELECT o.provider_id AS "ProviderId", c.name_en AS "Category", o.jobs::int AS "Jobs", o.average AS "Average",
                   (k.jobs - o.all_jobs)::int AS "OtherJobs", (k.providers - 1)::int AS "OtherProviders",
                   coalesce((k.total - o.all_total) / nullif(k.jobs - o.all_jobs, 0), 0) AS "OtherAverage"
            FROM own o JOIN kinds k ON k.category_id = o.category_id AND k.booking_type = o.booking_type JOIN categories c ON c.id = o.category_id
            WHERE o.jobs > 0
            """).ToListAsync(cancellationToken);
        return rows.Select(r => new PriceFacts(r.ProviderId, r.Category, r.Jobs, r.Average, r.OtherJobs, r.OtherProviders, r.OtherAverage)).ToList();
    }

    public async Task AddCheckAsync(Guid providerId, Guid adminId, string note, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var at = now.ToUniversalTime();
        await db.Database.ExecuteSqlAsync($"INSERT INTO provider_checks (provider_id, admin_id, note, created_at) VALUES ({providerId}, {adminId}, {note}, {at})", cancellationToken);
        await db.Database.ExecuteSqlAsync($"UPDATE provider_profiles SET paused_at = NULL WHERE user_id = {providerId} AND paused_at IS NOT NULL", cancellationToken);
    }

    public async Task<IReadOnlyList<ReceiptPhoto>> ListReceiptsOfAsync(Guid providerId, int take, CancellationToken cancellationToken)
    {
        var rows = await db.Database.SqlQuery<ReceiptRow>($"""
            SELECT b.id AS "BookingId", b.code AS "BookingCode", a.file_key AS "FileKey"
            FROM booking_receipts r JOIN bookings b ON b.id = r.booking_id JOIN attachments a ON a.id = r.attachment_id
            WHERE b.provider_id = {providerId} ORDER BY r.created_at DESC LIMIT {take}
            """).ToListAsync(cancellationToken);
        return rows.Select(r => new ReceiptPhoto(r.BookingId, r.BookingCode, r.FileKey)).ToList();
    }

    public async Task<IReadOnlyList<ReceiptPhoto>> ListReceiptsAsync(Guid bookingId, CancellationToken cancellationToken)
    {
        var rows = await db.Database.SqlQuery<ReceiptRow>($"""
            SELECT b.id AS "BookingId", b.code AS "BookingCode", a.file_key AS "FileKey"
            FROM booking_receipts r JOIN bookings b ON b.id = r.booking_id JOIN attachments a ON a.id = r.attachment_id
            WHERE r.booking_id = {bookingId} ORDER BY r.created_at
            """).ToListAsync(cancellationToken);
        return rows.Select(r => new ReceiptPhoto(r.BookingId, r.BookingCode, r.FileKey)).ToList();
    }

    public Task AddReceiptAsync(Guid bookingId, Guid attachmentId, DateTimeOffset now, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync($"INSERT INTO booking_receipts (attachment_id, booking_id, created_at) VALUES ({attachmentId}, {bookingId}, {now.ToUniversalTime()})", cancellationToken);
}

internal sealed class MarkRow
{
    public Guid BookingId { get; set; }
    public string BookingCode { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public int Points { get; set; }
    public string? Details { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

internal sealed class PausedRow
{
    public Guid ProviderId { get; set; }
    public string BusinessName { get; set; } = string.Empty;
    public DateTimeOffset PausedAt { get; set; }
}

internal sealed class FactsRow
{
    public Guid ProviderId { get; set; }
    public string BusinessName { get; set; } = string.Empty;
    public int Finished { get; set; }
    public int Cancelled { get; set; }
    public int PaidJobs { get; set; }
    public decimal PaidTotal { get; set; }
    public decimal PartsTotal { get; set; }
    public int PaidOutside { get; set; }
    public int PriceComplaints { get; set; }
}

internal sealed class PriceRow
{
    public Guid ProviderId { get; set; }
    public string Category { get; set; } = string.Empty;
    public int Jobs { get; set; }
    public decimal Average { get; set; }
    public int OtherJobs { get; set; }
    public int OtherProviders { get; set; }
    public decimal OtherAverage { get; set; }
}

internal sealed class ReceiptRow
{
    public Guid BookingId { get; set; }
    public string BookingCode { get; set; } = string.Empty;
    public string FileKey { get; set; } = string.Empty;
}
