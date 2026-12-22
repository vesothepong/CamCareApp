using System.Globalization;
using Microsoft.EntityFrameworkCore;
using CamCare.Application.Features.Marketplace;
using CamCare.Domain;

namespace CamCare.Infrastructure.Persistence;

/// <summary>
/// The provider's earnings, one line per paid booking, in one SQL statement. A booking's earnings are what the ledger
/// gives the provider after any refund (a late cancellation leaves their share); the commission is CamCare's part after refunds.
/// </summary>
internal sealed class EarningsSource(AppDbContext db) : IEarningsSource
{
    public async Task<IReadOnlyList<EarningLine>> ListAsync(Guid providerId, CancellationToken cancellationToken)
    {
        var rows = await db.Database.SqlQuery<EarningRow>($"""
            SELECT b.id AS "BookingId", b.code AS "Code", b.status::text AS "Status", b.total AS "Total", b.currency AS "Currency",
                   e.earnings AS "Earnings", COALESCE(c.commission, 0) AS "Commission", e.paid_at AS "PaidAt",
                   CASE WHEN b.status = 'completed' AND NOT EXISTS (SELECT 1 FROM disputes d WHERE d.booking_id = b.id)
                        THEN b.status_changed_at END AS "ReportableSince"
            FROM (
              SELECT l.booking_id,
                     sum(CASE WHEN l.direction = 'credit' THEN l.amount ELSE -l.amount END) AS earnings,
                     min(l.created_at) FILTER (WHERE l.entry_type = 'provider_earning') AS paid_at
              FROM ledger_entries l
              WHERE l.account_type = 'provider' AND l.account_id = {providerId} AND l.booking_id IS NOT NULL
                AND l.entry_type IN ('provider_earning', 'refund')
              GROUP BY l.booking_id
            ) e
            JOIN bookings b ON b.id = e.booking_id
            LEFT JOIN (
              SELECT l.booking_id, sum(CASE WHEN l.direction = 'credit' THEN l.amount ELSE -l.amount END) AS commission
              FROM ledger_entries l
              WHERE l.account_type = 'platform' AND l.booking_id IS NOT NULL AND l.entry_type IN ('platform_commission', 'refund')
              GROUP BY l.booking_id
            ) c ON c.booking_id = e.booking_id
            WHERE e.paid_at IS NOT NULL
            ORDER BY e.paid_at DESC
            """).ToListAsync(cancellationToken);

        return rows.Select(r => new EarningLine(
            r.BookingId, r.Code, ParseStatus(r.Status), r.Total ?? r.Earnings + r.Commission, r.Commission, r.Earnings, r.Currency.Trim(), r.PaidAt) { ReportableSince = r.ReportableSince }).ToList();
    }

    /// <summary>"payment_pending" to BookingStatus.PaymentPending.</summary>
    internal static BookingStatus ParseStatus(string value) =>
        Enum.Parse<BookingStatus>(string.Concat(value.Split('_').Select(p => char.ToUpper(p[0], CultureInfo.InvariantCulture) + p[1..])));
}

internal sealed class EarningRow
{
    public Guid BookingId { get; set; }

    public string Code { get; set; } = string.Empty;

    public string Status { get; set; } = string.Empty;

    public decimal? Total { get; set; }

    public string Currency { get; set; } = "USD";

    public decimal Earnings { get; set; }

    public decimal Commission { get; set; }

    public DateTimeOffset PaidAt { get; set; }

    public DateTimeOffset? ReportableSince { get; set; }
}
