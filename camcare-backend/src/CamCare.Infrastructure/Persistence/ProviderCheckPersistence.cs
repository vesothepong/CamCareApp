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
              AND (SELECT count(*) FROM provider_marks m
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
            SELECT b.id AS "BookingId", b.code AS "BookingCode", m.reason AS "Reason", m.created_at AS "CreatedAt",
                   CASE WHEN m.reason = 'cant_do' THEN b.cancel_reason ELSE coalesce(d.admin_note, d.reason) END AS "Details"
            FROM provider_marks m JOIN bookings b ON b.id = m.booking_id LEFT JOIN disputes d ON d.id = m.dispute_id
            WHERE m.provider_id = {providerId} AND m.created_at >= {from}
              AND m.created_at > coalesce((SELECT max(c.created_at) FROM provider_checks c WHERE c.provider_id = {providerId}), '-infinity')
            ORDER BY m.created_at DESC
            """).ToListAsync(cancellationToken);
        return rows.Select(r => new ProviderMark(r.BookingId, r.BookingCode, r.Reason == "cant_do" ? MarkReason.CantDo : MarkReason.Decided, r.Details, r.CreatedAt)).ToList();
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
            ), jobs AS (
              SELECT b.provider_id, b.status::text AS status, b.total, b.currency,
                     coalesce((SELECT sum(l.amount) FROM quotation_line_items l WHERE l.version_id = b.accepted_version_id AND l.kind = 'material'), 0)
                       + coalesce((SELECT sum(x.parts_amount) FROM extra_works x WHERE x.booking_id = b.id AND x.status = 'paid'), 0) AS parts,
                     EXISTS (SELECT 1 FROM payments y WHERE y.booking_id = b.id AND y.status IN ('succeeded', 'refunded', 'partially_refunded')) AS paid,
                     b.accepted_version_id IS NOT NULL AS agreed
              FROM bookings b JOIN counted n ON n.id = b.provider_id
              WHERE b.status_changed_at > n.since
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
            WITH jobs AS (
              SELECT b.provider_id, s.category_id, b.booking_type, b.total, b.status_changed_at
              FROM bookings b JOIN services s ON s.id = b.service_id
              WHERE b.status IN ('paid', 'in_progress', 'awaiting_confirmation', 'completed') AND b.currency = 'USD' AND b.total > 0 AND b.status_changed_at > {others}
            ), mine AS (
              SELECT j.provider_id, j.category_id, j.booking_type, count(*) AS jobs, avg(j.total) AS average
              FROM jobs j
              WHERE j.status_changed_at > greatest({from}::timestamptz, coalesce((SELECT max(c.created_at) FROM provider_checks c WHERE c.provider_id = j.provider_id), '-infinity'))
              GROUP BY j.provider_id, j.category_id, j.booking_type
            )
            SELECT m.provider_id AS "ProviderId", c.name_en AS "Category", m.jobs::int AS "Jobs", m.average AS "Average",
                   count(o.total)::int AS "OtherJobs", count(DISTINCT o.provider_id)::int AS "OtherProviders", coalesce(avg(o.total), 0) AS "OtherAverage"
            FROM mine m JOIN categories c ON c.id = m.category_id
            LEFT JOIN jobs o ON o.category_id = m.category_id AND o.booking_type = m.booking_type AND o.provider_id <> m.provider_id
            GROUP BY m.provider_id, c.name_en, m.booking_type, m.jobs, m.average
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
