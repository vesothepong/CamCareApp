using Microsoft.EntityFrameworkCore;
using CamCare.Application.Features.Accounts;
using CamCare.Application.Features.Admin;

namespace CamCare.Infrastructure.Persistence;

/// <summary>Deleting an account in SQL. Runs inside the request's transaction (the handler opens it first).</summary>
internal sealed class AccountDeletionStore(AppDbContext db) : IAccountDeletionStore
{
    public Task<IReadOnlyList<string>> OpenBookingCodesAsync(Guid userId, CancellationToken cancellationToken) =>
        CodesAsync(db.Database.SqlQuery<string>($"""
            SELECT code AS "Value" FROM bookings
            WHERE (customer_id = {userId} OR provider_id = {userId})
              AND status NOT IN ('completed', 'declined', 'expired', 'rejected', 'cancelled', 'refunded')
            ORDER BY created_at
            """), cancellationToken);

    public Task<IReadOnlyList<string>> RefundsOwedAsync(Guid userId, CancellationToken cancellationToken) =>
        CodesAsync(db.Database.SqlQuery<string>($"""
            SELECT DISTINCT b.code AS "Value" FROM refunds r
            JOIN payments p ON p.id = r.payment_id JOIN bookings b ON b.id = p.booking_id
            WHERE b.customer_id = {userId} AND r.status = 'pending'
            """), cancellationToken);

    public async Task<IReadOnlyList<string>> EraseAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var at = now.ToUniversalTime();
        var database = db.Database;

        // Phone codes still waiting for this number, then the person: no way to reach or identify them is left.
        await database.ExecuteSqlAsync($"DELETE FROM otp_challenges WHERE phone = (SELECT phone FROM users WHERE id = {userId})", cancellationToken);
        await database.ExecuteSqlAsync($"""
            UPDATE users SET display_name = 'Deleted user', phone = NULL, email = NULL, password_hash = NULL, phone_verified_at = NULL,
                   totp_secret_protected = NULL, totp_enabled_at = NULL, totp_last_step = NULL, failed_login_count = 0, locked_until = NULL,
                   status = 'deleted', deleted_at = {at}
            WHERE id = {userId} AND status <> 'deleted'
            """, cancellationToken);

        // Sessions end; reset codes, Telegram, phone push tokens and alerts go.
        await database.ExecuteSqlAsync($"UPDATE refresh_tokens SET revoked_at = {at} WHERE user_id = {userId} AND revoked_at IS NULL", cancellationToken);
        await database.ExecuteSqlAsync($"DELETE FROM password_resets WHERE user_id = {userId}", cancellationToken);
        await database.ExecuteSqlAsync($"DELETE FROM telegram_link_codes WHERE user_id = {userId}", cancellationToken);
        await database.ExecuteSqlAsync($"DELETE FROM telegram_links WHERE user_id = {userId}", cancellationToken);
        await database.ExecuteSqlAsync($"DELETE FROM device_tokens WHERE user_id = {userId}", cancellationToken);
        await database.ExecuteSqlAsync($"DELETE FROM notifications WHERE user_id = {userId}", cancellationToken);

        // Saved addresses go, and the address and map pin on their past bookings are removed (the district stays, for the numbers).
        await database.ExecuteSqlAsync($"UPDATE customer_profiles SET default_address_id = NULL WHERE user_id = {userId}", cancellationToken);
        await database.ExecuteSqlAsync($"DELETE FROM addresses WHERE customer_id = {userId}", cancellationToken);
        await database.ExecuteSqlAsync($"DELETE FROM refund_accounts WHERE customer_id = {userId}", cancellationToken);
        await database.ExecuteSqlAsync($"UPDATE bookings SET address_line = 'Removed: account deleted', latitude = NULL, longitude = NULL WHERE customer_id = {userId}", cancellationToken);

        // A provider leaves search for good: services off, no bio, photos and documents removed, payout account emptied.
        await database.ExecuteSqlAsync($"""
            UPDATE provider_profiles SET business_name = 'Deleted provider', bio = NULL, status = 'suspended' WHERE user_id = {userId}
            """, cancellationToken);
        await database.ExecuteSqlAsync($"DELETE FROM provider_work_areas WHERE provider_id = {userId}", cancellationToken);
        await database.ExecuteSqlAsync($"UPDATE services SET is_active = false WHERE provider_id = {userId}", cancellationToken);
        await database.ExecuteSqlAsync($"""
            DELETE FROM payout_accounts a WHERE a.provider_id = {userId} AND NOT EXISTS (SELECT 1 FROM payouts p WHERE p.account_id = a.id)
            """, cancellationToken);

        // An account that was paid before keeps its row for the payout records, without the number or the name.
        await database.ExecuteSqlAsync($"""
            UPDATE payout_accounts SET account_name = 'Removed', bank_name = '', protected_ref = 'removed', protected_khqr = NULL, updated_at = {at} WHERE provider_id = {userId}
            """, cancellationToken);
        var photos = await database.SqlQuery<string>($"""DELETE FROM provider_photos WHERE provider_id = {userId} RETURNING file_key AS "Value" """).ToListAsync(cancellationToken);
        var documents = await database.SqlQuery<string>($"""DELETE FROM provider_documents WHERE provider_id = {userId} RETURNING file_key AS "Value" """).ToListAsync(cancellationToken);
        return [.. photos, .. documents];
    }

    private static async Task<IReadOnlyList<string>> CodesAsync(IQueryable<string> query, CancellationToken cancellationToken) =>
        await query.ToListAsync(cancellationToken);
}

/// <summary>The global commission rules, kept as history: a change adds a rule from now on.</summary>
internal sealed class SettingsStore(AppDbContext db) : ISettingsStore
{
    public async Task<IReadOnlyList<CommissionChange>> GlobalCommissionHistoryAsync(DateTimeOffset now, int take, CancellationToken cancellationToken)
    {
        var at = now.ToUniversalTime();
        var rows = await db.Database.SqlQuery<CommissionRow>($"""
            SELECT c.rate_percent AS "RatePercent", c.effective_from AS "Since", u.display_name AS "ChangedBy", c.note AS "Note"
            FROM commission_rules c LEFT JOIN users u ON u.id = c.changed_by
            WHERE c.scope = 'global' AND c.effective_from <= {at}
            ORDER BY c.effective_from DESC, c.id
            LIMIT {take}
            """).ToListAsync(cancellationToken);
        return rows.Select(r => new CommissionChange(r.RatePercent, r.Since, r.ChangedBy, r.Note)).ToList();
    }

    public Task AddGlobalCommissionAsync(decimal ratePercent, Guid adminId, string note, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var at = now.ToUniversalTime();
        return db.Database.ExecuteSqlAsync($"""
            INSERT INTO commission_rules (scope, scope_id, rate_percent, effective_from, changed_by, note)
            VALUES ('global', NULL, {ratePercent}, {at}, {adminId}, {note})
            """, cancellationToken);
    }

    private sealed class CommissionRow
    {
        public decimal RatePercent { get; set; }

        public DateTimeOffset Since { get; set; }

        public string? ChangedBy { get; set; }

        public string? Note { get; set; }
    }
}

/// <summary>Rows for the CSV exports.</summary>
internal sealed class ExportQueries(AppDbContext db) : IExportQueries
{
    public async Task<IReadOnlyList<PayoutExportRow>> PayoutsAsync(DateTimeOffset since, DateTimeOffset until, CancellationToken cancellationToken)
    {
        var (start, end) = (since.ToUniversalTime(), until.ToUniversalTime());
        var rows = await db.Database.SqlQuery<PayoutRow>($"""
            SELECT p.paid_at AS "PaidAt", pp.business_name AS "BusinessName", p.amount AS "Amount", p.currency AS "Currency",
                   p.reference AS "Reference", u.display_name AS "PaidBy"
            FROM payouts p JOIN provider_profiles pp ON pp.user_id = p.provider_id LEFT JOIN users u ON u.id = p.paid_by
            WHERE p.status = 'paid' AND p.paid_at >= {start} AND p.paid_at < {end}
            ORDER BY p.paid_at, p.id
            """).ToListAsync(cancellationToken);
        return rows.Select(r => new PayoutExportRow(r.PaidAt, r.BusinessName, r.Amount, r.Currency.Trim(), r.Reference ?? string.Empty, r.PaidBy)).ToList();
    }

    public async Task<IReadOnlyList<BookingExportRow>> CompletedBookingsAsync(DateTimeOffset since, DateTimeOffset until, CancellationToken cancellationToken)
    {
        var (start, end) = (since.ToUniversalTime(), until.ToUniversalTime());
        var rows = await db.Database.SqlQuery<BookingRow>($"""
            SELECT b.code AS "Code", h.completed_at AS "CompletedAt", s.title_en AS "Service", pp.business_name AS "Provider",
                   b.address_district AS "District", COALESCE(b.total, 0) AS "Total", COALESCE(b.commission_amount, 0) AS "Commission",
                   b.currency AS "Currency"
            FROM bookings b
            JOIN LATERAL (SELECT max(created_at) AS completed_at FROM booking_status_history
                          WHERE booking_id = b.id AND to_status = 'completed') h ON true
            JOIN services s ON s.id = b.service_id
            JOIN provider_profiles pp ON pp.user_id = b.provider_id
            WHERE b.status = 'completed' AND h.completed_at >= {start} AND h.completed_at < {end}
            ORDER BY h.completed_at, b.code
            """).ToListAsync(cancellationToken);
        return rows.Select(r => new BookingExportRow(r.Code, r.CompletedAt, r.Service, r.Provider, r.District, r.Total, r.Commission,
            r.Total - r.Commission, r.Currency.Trim())).ToList();
    }

    private sealed class PayoutRow
    {
        public DateTimeOffset PaidAt { get; set; }

        public string BusinessName { get; set; } = null!;

        public decimal Amount { get; set; }

        public string Currency { get; set; } = null!;

        public string? Reference { get; set; }

        public string? PaidBy { get; set; }
    }

    private sealed class BookingRow
    {
        public string Code { get; set; } = null!;

        public DateTimeOffset CompletedAt { get; set; }

        public string Service { get; set; } = null!;

        public string Provider { get; set; } = null!;

        public string District { get; set; } = null!;

        public decimal Total { get; set; }

        public decimal Commission { get; set; }

        public string Currency { get; set; } = null!;
    }
}
