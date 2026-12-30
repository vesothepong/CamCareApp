using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using CamCare.Application.Features.MoneySafety;

namespace CamCare.Infrastructure.Persistence;

/// <summary>
/// Refunds, disputes, payout accounts and payouts, in SQL. Statements run on the unit of work's connection, so after
/// <c>CheckpointAsync</c> they share its transaction. Account numbers are encrypted with keys kept outside the database.
/// </summary>
internal sealed class MoneyStore(AppDbContext db, IDataProtectionProvider protection) : IMoneyStore
{
    private readonly IDataProtector _accounts = protection.CreateProtector("CamCare.PayoutAccounts.v1");
    private readonly IDataProtector _refundAccounts = protection.CreateProtector("CamCare.RefundAccounts.v1");

    /// <summary>
    /// A payment that arrived after its booking or extra had closed is refunded by hand (see PaymentConfirmer), so it is
    /// left out: only the job's own payment and extras that were added to the job count.
    /// </summary>
    public async Task<IReadOnlyList<PaidPayment>> ListPaidPaymentsAsync(Guid bookingId, CancellationToken cancellationToken) =>
        (await db.Database.SqlQuery<PaidPaymentRow>($"""
            SELECT p.id AS "Id", p.amount AS "Amount"
            FROM payments p LEFT JOIN extra_works e ON e.id = p.extra_work_id
            WHERE p.booking_id = {bookingId} AND p.status IN ('succeeded', 'partially_refunded', 'refunded')
              AND (p.extra_work_id IS NULL OR e.status = 'paid')
            ORDER BY (p.extra_work_id IS NOT NULL), p.paid_at
            """).ToListAsync(cancellationToken)).Select(p => new PaidPayment(p.Id, p.Amount)).ToList();

    public Task AddRefundAsync(Guid bookingId, Guid paymentId, decimal amount, string currency, string reason, Guid? decidedBy, DateTimeOffset now, CancellationToken cancellationToken)
    {
        // The refund's currency is the payment's: the refunds table has no column of its own for it.
        _ = currency;
        return db.Database.ExecuteSqlAsync($"""
            INSERT INTO refunds (booking_id, payment_id, amount, reason, status, decided_by, created_at)
            VALUES ({bookingId}, {paymentId}, {amount}, {reason}::text, 'pending', {decidedBy}::uuid, {now.ToUniversalTime()})
            """, cancellationToken);
    }

    public async Task<RefundRecord?> FindRefundAsync(Guid refundId, CancellationToken cancellationToken) =>
        (await RefundsAsync(db.Database.SqlQuery<RefundRow>($"""
            SELECT r.id AS "Id", r.booking_id AS "BookingId", r.payment_id AS "PaymentId", r.amount AS "Amount", p.currency AS "Currency",
                   r.reason AS "Reason", r.status::text AS "Status", r.gateway_ref AS "Reference", r.created_at AS "CreatedAt", r.sent_at AS "SentAt",
                   r.sent_to AS "SentTo"
            FROM refunds r JOIN payments p ON p.id = r.payment_id
            WHERE r.id = {refundId}
            """), cancellationToken)) is [var refund, ..] ? refund : null;

    public Task<IReadOnlyList<RefundRecord>> ListRefundsAsync(Guid bookingId, CancellationToken cancellationToken) =>
        RefundsAsync(db.Database.SqlQuery<RefundRow>($"""
            SELECT r.id AS "Id", r.booking_id AS "BookingId", r.payment_id AS "PaymentId", r.amount AS "Amount", p.currency AS "Currency",
                   r.reason AS "Reason", r.status::text AS "Status", r.gateway_ref AS "Reference", r.created_at AS "CreatedAt", r.sent_at AS "SentAt",
                   r.sent_to AS "SentTo"
            FROM refunds r JOIN payments p ON p.id = r.payment_id
            WHERE r.booking_id = {bookingId}
            ORDER BY r.created_at
            """), cancellationToken);

    public async Task<bool> MarkRefundSentAsync(Guid refundId, string reference, string? sentTo, Guid adminId, DateTimeOffset now, CancellationToken cancellationToken) =>
        await db.Database.ExecuteSqlAsync($"""
            UPDATE refunds SET status = 'succeeded', gateway_ref = {reference}, sent_to = {sentTo}::text, sent_at = {now.ToUniversalTime()},
                   decided_by = COALESCE(decided_by, {adminId})
            WHERE id = {refundId} AND status = 'pending'
            """, cancellationToken) == 1;

    public Task<decimal> RefundedSoFarAsync(Guid paymentId, CancellationToken cancellationToken) =>
        db.Database.SqlQuery<decimal>($"""
            SELECT COALESCE(sum(amount), 0) AS "Value" FROM refunds WHERE payment_id = {paymentId} AND status = 'succeeded'
            """).SingleAsync(cancellationToken);

    public async Task<IReadOnlyList<AdminRefundRow>> ListRefundsToSendAsync(CancellationToken cancellationToken)
    {
        var rows = await db.Database.SqlQuery<AdminRefundRowData>($"""
            SELECT r.id AS "Id", b.id AS "BookingId", b.code AS "BookingCode", u.display_name AS "CustomerName", u.phone AS "CustomerPhone",
                   u.email AS "CustomerEmail", r.amount AS "Amount", p.currency AS "Currency", r.reason AS "Reason",
                   p.gateway_ref AS "PaymentReference", r.created_at AS "CreatedAt", a.bank_name AS "BankName", a.account_name AS "AccountName",
                   a.protected_ref AS "ProtectedRef", a.protected_khqr AS "ProtectedKhqr", a.updated_at AS "AccountUpdatedAt"
            FROM refunds r
            JOIN payments p ON p.id = r.payment_id
            JOIN bookings b ON b.id = r.booking_id
            JOIN users u ON u.id = b.customer_id
            LEFT JOIN refund_accounts a ON a.customer_id = b.customer_id
            WHERE r.status = 'pending'
            ORDER BY r.created_at
            """).ToListAsync(cancellationToken);
        return rows.Select(r => new AdminRefundRow(r.Id, r.BookingId, r.BookingCode, r.CustomerName, r.CustomerPhone, r.CustomerEmail,
            r.Amount, r.Currency.Trim(), r.Reason, r.PaymentReference, r.CreatedAt)
        {
            Account = r.ProtectedRef is null
                ? null
                : new RefundAccountRecord(r.BankName ?? string.Empty, r.AccountName ?? string.Empty, _refundAccounts.Unprotect(r.ProtectedRef), r.AccountUpdatedAt ?? r.CreatedAt)
                {
                    Khqr = r.ProtectedKhqr is null ? null : _refundAccounts.Unprotect(r.ProtectedKhqr),
                },
        }).ToList();
    }

    public async Task<RefundAccountRecord?> FindRefundAccountAsync(Guid customerId, CancellationToken cancellationToken)
    {
        var rows = await db.Database.SqlQuery<RefundAccountRow>($"""
            SELECT bank_name AS "BankName", account_name AS "AccountName", protected_ref AS "ProtectedRef", protected_khqr AS "ProtectedKhqr", updated_at AS "UpdatedAt"
            FROM refund_accounts WHERE customer_id = {customerId}
            """).ToListAsync(cancellationToken);
        return rows.Count == 0
            ? null
            : new RefundAccountRecord(rows[0].BankName, rows[0].AccountName, _refundAccounts.Unprotect(rows[0].ProtectedRef), rows[0].UpdatedAt)
            {
                Khqr = rows[0].ProtectedKhqr is { } khqr ? _refundAccounts.Unprotect(khqr) : null,
            };
    }

    public Task SaveRefundAccountAsync(Guid customerId, string bankName, string accountName, string accountNumber, string? khqr, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var protectedRef = _refundAccounts.Protect(accountNumber);
        var protectedKhqr = khqr is null ? null : _refundAccounts.Protect(khqr);
        var at = now.ToUniversalTime();
        return db.Database.ExecuteSqlAsync($"""
            INSERT INTO refund_accounts (customer_id, bank_name, account_name, protected_ref, protected_khqr, updated_at)
            VALUES ({customerId}, {bankName}, {accountName}, {protectedRef}, {protectedKhqr}::text, {at})
            ON CONFLICT (customer_id) DO UPDATE
            SET bank_name = excluded.bank_name, account_name = excluded.account_name,
                protected_ref = excluded.protected_ref, protected_khqr = excluded.protected_khqr, updated_at = excluded.updated_at
            """, cancellationToken);
    }

    public async Task<Guid?> OpenDisputeAsync(Guid bookingId, Guid openedBy, string reason, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var ids = await db.Database.SqlQuery<Guid>($"""
            INSERT INTO disputes (booking_id, opened_by, reason, created_at)
            VALUES ({bookingId}, {openedBy}, {reason}, {now.ToUniversalTime()})
            ON CONFLICT (booking_id) WHERE status = 'open' DO NOTHING
            RETURNING id AS "Value"
            """).ToListAsync(cancellationToken);
        return ids.Count == 0 ? null : ids[0];
    }

    public async Task<DisputeRecord?> FindDisputeForBookingAsync(Guid bookingId, CancellationToken cancellationToken) =>
        Dispute(await db.Database.SqlQuery<DisputeRow>($"""
            SELECT id AS "Id", booking_id AS "BookingId", opened_by AS "OpenedBy", reason AS "Reason", status::text AS "Status",
                   decision::text AS "Decision", refund_amount AS "RefundAmount", provider_response AS "ProviderResponse",
                   provider_responded_at AS "ProviderRespondedAt", admin_note AS "AdminNote", created_at AS "CreatedAt", decided_at AS "DecidedAt",
                   kind AS "Kind", answer_by AS "AnswerBy", customer_agreed AS "CustomerAgreed", customer_response AS "CustomerResponse", fault AS "Fault"
            FROM disputes WHERE booking_id = {bookingId}
            ORDER BY created_at DESC LIMIT 1
            """).ToListAsync(cancellationToken));

    public async Task<DisputeRecord?> FindDisputeAsync(Guid disputeId, CancellationToken cancellationToken) =>
        Dispute(await db.Database.SqlQuery<DisputeRow>($"""
            SELECT id AS "Id", booking_id AS "BookingId", opened_by AS "OpenedBy", reason AS "Reason", status::text AS "Status",
                   decision::text AS "Decision", refund_amount AS "RefundAmount", provider_response AS "ProviderResponse",
                   provider_responded_at AS "ProviderRespondedAt", admin_note AS "AdminNote", created_at AS "CreatedAt", decided_at AS "DecidedAt",
                   kind AS "Kind", answer_by AS "AnswerBy", customer_agreed AS "CustomerAgreed", customer_response AS "CustomerResponse", fault AS "Fault"
            FROM disputes WHERE id = {disputeId}
            """).ToListAsync(cancellationToken));

    public async Task<bool> RespondToDisputeAsync(Guid disputeId, string response, DateTimeOffset now, CancellationToken cancellationToken) =>
        await db.Database.ExecuteSqlAsync($"""
            UPDATE disputes SET provider_response = {response}, provider_responded_at = {now.ToUniversalTime()}
            WHERE id = {disputeId} AND status = 'open' AND provider_response IS NULL
            """, cancellationToken) == 1;

    public async Task<bool> ResolveDisputeAsync(Guid disputeId, DisputeDecision decision, decimal? refundAmount, Guid decidedBy, string? note, ProblemFault? fault, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var whose = fault?.ToString().ToLowerInvariant();
        var value = decision switch
        {
            DisputeDecision.Refund => "refund",
            DisputeDecision.PartialRefund => "partial_refund",
            _ => "release",
        };
        return await db.Database.ExecuteSqlAsync($"""
            UPDATE disputes
            SET status = 'resolved', decision = {value}::dispute_decision, refund_amount = {refundAmount}::numeric,
                decided_by = {decidedBy}, decided_at = {now.ToUniversalTime()}, admin_note = {note}::text, fault = {whose}::text
            WHERE id = {disputeId} AND status = 'open'
            """, cancellationToken) == 1;
    }

    public async Task<IReadOnlyList<AdminDisputeRow>> ListOpenDisputesAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var at = now.ToUniversalTime();
        var rows = await db.Database.SqlQuery<AdminDisputeRowData>($"""
            SELECT d.id AS "Id", b.id AS "BookingId", b.code AS "BookingCode", s.title_en AS "ServiceTitle", c.display_name AS "CustomerName",
                   p.business_name AS "ProviderName", b.total AS "Total", b.currency AS "Currency", d.reason AS "Reason",
                   d.provider_response AS "ProviderResponse", d.created_at AS "CreatedAt", b.customer_id AS "CustomerId", b.provider_id AS "ProviderId",
                   d.kind AS "Kind", d.customer_response AS "CustomerResponse"
            FROM disputes d
            JOIN bookings b ON b.id = d.booking_id
            JOIN services s ON s.id = b.service_id
            JOIN users c ON c.id = b.customer_id
            JOIN provider_profiles p ON p.user_id = b.provider_id
            WHERE d.status = 'open' AND (d.kind IS NULL OR d.customer_responded_at IS NOT NULL OR d.provider_responded_at IS NOT NULL
                    OR d.answer_by <= {at} - CASE WHEN d.kind = 'nobody_came' THEN interval '1 hour' ELSE interval '0' END)
            ORDER BY d.created_at
            """).ToListAsync(cancellationToken);
        return rows.Select(r => new AdminDisputeRow(r.Id, r.BookingId, r.BookingCode, r.ServiceTitle, r.CustomerName, r.ProviderName,
            r.Total ?? 0m, r.Currency.Trim(), r.Reason, r.ProviderResponse, r.CreatedAt)
        {
            CustomerId = r.CustomerId,
            ProviderId = r.ProviderId,
            Kind = KindOf(r.Kind),
            CustomerResponse = r.CustomerResponse,
        }).ToList();
    }

    public async Task<Guid?> OpenProblemAsync(Guid bookingId, Guid openedBy, ProblemKind kind, string text, DateTimeOffset answerBy, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var name = kind switch { ProblemKind.CantRepair => "cant_repair", ProblemKind.NobodyCame => "nobody_came", _ => "customer_absent" };
        var ids = await db.Database.SqlQuery<Guid>($"""
            INSERT INTO disputes (booking_id, opened_by, reason, kind, answer_by, created_at)
            VALUES ({bookingId}, {openedBy}, {text}, {name}, {answerBy.ToUniversalTime()}, {now.ToUniversalTime()})
            ON CONFLICT (booking_id) WHERE status = 'open' DO NOTHING
            RETURNING id AS "Value"
            """).ToListAsync(cancellationToken);
        return ids.Count == 0 ? null : ids[0];
    }

    public async Task<bool> AnswerProblemAsync(Guid disputeId, bool agrees, string? text, DateTimeOffset now, CancellationToken cancellationToken) =>
        await db.Database.ExecuteSqlAsync($"""
            UPDATE disputes SET customer_agreed = {agrees}, customer_response = {text}::text, customer_responded_at = {now.ToUniversalTime()}
            WHERE id = {disputeId} AND status = 'open' AND customer_responded_at IS NULL
            """, cancellationToken) == 1;

    public async Task<IReadOnlyList<Guid>> ListUnansweredNobodyCameAsync(DateTimeOffset now, int limit, CancellationToken cancellationToken) =>
        await db.Database.SqlQuery<Guid>($"""
            SELECT booking_id AS "Value" FROM disputes
            WHERE status = 'open' AND kind = 'nobody_came' AND provider_responded_at IS NULL AND answer_by <= {now.ToUniversalTime()}
            ORDER BY answer_by LIMIT {limit}
            """).ToListAsync(cancellationToken);

    public Task AddEvidenceAsync(Guid disputeId, Guid attachmentId, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync($"INSERT INTO dispute_evidence (dispute_id, attachment_id) VALUES ({disputeId}, {attachmentId})", cancellationToken);

    public async Task<IReadOnlyList<DisputeEvidence>> ListEvidenceAsync(IReadOnlyCollection<Guid> disputeIds, CancellationToken cancellationToken)
    {
        var ids = disputeIds.ToArray();
        var rows = await db.Database.SqlQuery<EvidenceRow>($"""
            SELECT e.dispute_id AS "DisputeId", a.uploader_id AS "UploaderId", a.file_key AS "FileKey"
            FROM dispute_evidence e JOIN attachments a ON a.id = e.attachment_id
            WHERE e.dispute_id = ANY({ids})
            ORDER BY a.created_at
            """).ToListAsync(cancellationToken);
        return rows.Select(r => new DisputeEvidence(r.DisputeId, r.UploaderId, r.FileKey)).ToList();
    }

    public Task AddMarkAsync(Guid providerId, Guid bookingId, Guid? disputeId, MarkReason reason, int points, Guid createdBy, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var name = reason switch { MarkReason.CantDo => "cant_do", MarkReason.NoShow => "no_show", _ => "decided" };
        return db.Database.ExecuteSqlAsync($"""
            INSERT INTO provider_marks (provider_id, booking_id, dispute_id, reason, points, created_by, created_at)
            VALUES ({providerId}, {bookingId}, {disputeId}::uuid, {name}, {points}, {createdBy}, {now.ToUniversalTime()})
            ON CONFLICT (booking_id) DO NOTHING
            """, cancellationToken);
    }

    public Task<bool> HasMarkAsync(Guid bookingId, CancellationToken cancellationToken) =>
        db.Database.SqlQuery<bool>($"""SELECT EXISTS (SELECT 1 FROM provider_marks WHERE booking_id = {bookingId}) AS "Value" """).SingleAsync(cancellationToken);

    public Task<int> CountMarksAsync(Guid providerId, DateTimeOffset since, CancellationToken cancellationToken) =>
        db.Database.SqlQuery<int>($"""
            SELECT coalesce(sum(points), 0)::int AS "Value" FROM provider_marks WHERE provider_id = {providerId} AND created_at >= {since.ToUniversalTime()}
            """).SingleAsync(cancellationToken);

    public async Task<bool> AddOutsidePaymentAsync(Guid bookingId, bool paid, decimal? amount, string? note, DateTimeOffset now, CancellationToken cancellationToken) =>
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO outside_payments (booking_id, paid, amount, note, created_at)
            VALUES ({bookingId}, {paid}, {amount}::numeric, {note}::text, {now.ToUniversalTime()})
            ON CONFLICT (booking_id) DO NOTHING
            """, cancellationToken) == 1;

    public Task<bool> HasOutsidePaymentAnswerAsync(Guid bookingId, CancellationToken cancellationToken) =>
        db.Database.SqlQuery<bool>($"""SELECT EXISTS (SELECT 1 FROM outside_payments WHERE booking_id = {bookingId}) AS "Value" """).SingleAsync(cancellationToken);

    private static ProblemKind? KindOf(string? kind) => kind switch
    {
        "cant_repair" => ProblemKind.CantRepair,
        "customer_absent" => ProblemKind.CustomerAbsent,
        "nobody_came" => ProblemKind.NobodyCame,
        _ => null,
    };

    public async Task<PayoutAccountRecord?> FindPayoutAccountAsync(Guid providerId, CancellationToken cancellationToken)
    {
        var rows = await db.Database.SqlQuery<PayoutAccountRow>($"""
            SELECT provider_id AS "ProviderId", id AS "Id", type::text AS "Type", bank_name AS "BankName", account_name AS "AccountName",
                   protected_ref AS "ProtectedRef", protected_khqr AS "ProtectedKhqr", updated_at AS "UpdatedAt"
            FROM payout_accounts WHERE provider_id = {providerId}
            """).ToListAsync(cancellationToken);
        if (rows.Count == 0)
        {
            return null;
        }

        return Account(rows[0]);
    }

    public async Task<IReadOnlyDictionary<Guid, PayoutAccountRecord>> FindPayoutAccountsAsync(IReadOnlyCollection<Guid> providerIds, CancellationToken cancellationToken)
    {
        var ids = providerIds.ToArray();
        var rows = await db.Database.SqlQuery<PayoutAccountRow>($"""
            SELECT provider_id AS "ProviderId", id AS "Id", type::text AS "Type", bank_name AS "BankName", account_name AS "AccountName",
                   protected_ref AS "ProtectedRef", protected_khqr AS "ProtectedKhqr", updated_at AS "UpdatedAt"
            FROM payout_accounts WHERE provider_id = ANY ({ids})
            """).ToListAsync(cancellationToken);
        return rows.ToDictionary(r => r.ProviderId, Account);
    }

    private PayoutAccountRecord Account(PayoutAccountRow r) =>
        new(r.Id, r.Type == "wallet" ? PayoutAccountType.Wallet : PayoutAccountType.Bank, r.BankName, r.AccountName,
            _accounts.Unprotect(r.ProtectedRef), r.UpdatedAt)
        {
            Khqr = r.ProtectedKhqr is null ? null : _accounts.Unprotect(r.ProtectedKhqr),
        };

    public Task SavePayoutAccountAsync(Guid providerId, PayoutAccountType type, string bankName, string accountName, string accountNumber, string? khqr, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var kind = type == PayoutAccountType.Wallet ? "wallet" : "bank";
        var protectedRef = _accounts.Protect(accountNumber);
        var protectedKhqr = khqr is null ? null : _accounts.Protect(khqr);
        var at = now.ToUniversalTime();
        return db.Database.ExecuteSqlAsync($"""
            INSERT INTO payout_accounts (provider_id, type, bank_name, account_name, protected_ref, protected_khqr, created_at, updated_at)
            VALUES ({providerId}, {kind}::payout_account_type, {bankName}, {accountName}, {protectedRef}, {protectedKhqr}::text, {at}, {at})
            ON CONFLICT (provider_id) DO UPDATE
            SET type = excluded.type, bank_name = excluded.bank_name, account_name = excluded.account_name,
                protected_ref = excluded.protected_ref, protected_khqr = excluded.protected_khqr, updated_at = excluded.updated_at
            """, cancellationToken);
    }

    public Task AddPayoutAsync(Guid providerId, Guid accountId, decimal amount, string currency, string reference, Guid adminId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var at = now.ToUniversalTime();
        return db.Database.ExecuteSqlAsync($"""
            INSERT INTO payouts (provider_id, account_id, amount, currency, status, requested_at, paid_at, reference, paid_by)
            VALUES ({providerId}, {accountId}, {amount}, {currency}, 'paid', {at}, {at}, {reference}, {adminId})
            """, cancellationToken);
    }

    public async Task<IReadOnlyList<PayoutRecord>> ListPayoutsAsync(Guid providerId, CancellationToken cancellationToken)
    {
        var rows = await db.Database.SqlQuery<PayoutRow>($"""
            SELECT id AS "Id", amount AS "Amount", currency AS "Currency", COALESCE(reference, '') AS "Reference", paid_at AS "PaidAt"
            FROM payouts WHERE provider_id = {providerId} AND status = 'paid'
            ORDER BY paid_at DESC
            """).ToListAsync(cancellationToken);
        return rows.Select(r => new PayoutRecord(r.Id, r.Amount, r.Currency.Trim(), r.Reference, r.PaidAt)).ToList();
    }

    public async Task<IReadOnlyList<PaidOut>> SumPayoutsAsync(CancellationToken cancellationToken)
    {
        var rows = await db.Database.SqlQuery<PaidOutRow>($"""
            SELECT provider_id AS "ProviderId", currency AS "Currency", sum(amount) AS "Amount"
            FROM payouts WHERE status = 'paid' GROUP BY provider_id, currency
            """).ToListAsync(cancellationToken);
        return rows.Select(r => new PaidOut(r.ProviderId, r.Currency.Trim(), r.Amount)).ToList();
    }

    public async Task<IReadOnlyList<Payee>> ListPayeesAsync(CancellationToken cancellationToken)
    {
        var rows = await db.Database.SqlQuery<PayeeRow>($"""
            SELECT p.user_id AS "ProviderId", p.business_name AS "BusinessName", u.phone AS "Phone",
                   (SELECT max(paid_at) FROM payouts o WHERE o.provider_id = p.user_id AND o.status = 'paid') AS "LastPaidAt"
            FROM provider_profiles p
            JOIN users u ON u.id = p.user_id
            WHERE EXISTS (SELECT 1 FROM ledger_entries l WHERE l.account_type = 'provider' AND l.account_id = p.user_id)
            ORDER BY p.business_name
            """).ToListAsync(cancellationToken);
        return rows.Select(r => new Payee(r.ProviderId, r.BusinessName, r.Phone, r.LastPaidAt)).ToList();
    }

    private static async Task<IReadOnlyList<RefundRecord>> RefundsAsync(IQueryable<RefundRow> query, CancellationToken cancellationToken) =>
        (await query.ToListAsync(cancellationToken))
        .Select(r => new RefundRecord(r.Id, r.BookingId, r.PaymentId, r.Amount, r.Currency.Trim(), r.Reason,
            r.Status == "succeeded" ? RefundState.Sent : RefundState.Pending, r.Reference, r.CreatedAt, r.SentAt) { SentTo = r.SentTo })
        .ToList();

    private static DisputeRecord? Dispute(List<DisputeRow> rows)
    {
        if (rows.Count == 0)
        {
            return null;
        }

        var r = rows[0];
        DisputeDecision? decision = r.Decision switch
        {
            "refund" => DisputeDecision.Refund,
            "partial_refund" => DisputeDecision.PartialRefund,
            "release" => DisputeDecision.Release,
            _ => null,
        };
        return new DisputeRecord(r.Id, r.BookingId, r.OpenedBy, r.Reason, r.Status == "open", decision, r.RefundAmount,
            r.ProviderResponse, r.ProviderRespondedAt, r.AdminNote, r.CreatedAt, r.DecidedAt)
        {
            Kind = KindOf(r.Kind),
            AnswerBy = r.AnswerBy,
            CustomerAgreed = r.CustomerAgreed,
            CustomerResponse = r.CustomerResponse,
            Fault = r.Fault switch
            {
                "provider" => ProblemFault.Provider,
                "nobody" => ProblemFault.Nobody,
                "customer" => ProblemFault.Customer,
                _ => null,
            },
        };
    }
}

internal sealed class PaidPaymentRow
{
    public Guid Id { get; set; }

    public decimal Amount { get; set; }
}

internal sealed class RefundRow
{
    public Guid Id { get; set; }

    public Guid BookingId { get; set; }

    public Guid PaymentId { get; set; }

    public decimal Amount { get; set; }

    public string Currency { get; set; } = "USD";

    public string? Reason { get; set; }

    public string Status { get; set; } = "pending";

    public string? Reference { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? SentAt { get; set; }

    public string? SentTo { get; set; }
}

internal sealed class RefundAccountRow
{
    public string BankName { get; set; } = string.Empty;

    public string AccountName { get; set; } = string.Empty;

    public string ProtectedRef { get; set; } = string.Empty;

    public string? ProtectedKhqr { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

internal sealed class AdminRefundRowData
{
    public Guid Id { get; set; }

    public Guid BookingId { get; set; }

    public string BookingCode { get; set; } = string.Empty;

    public string CustomerName { get; set; } = string.Empty;

    public string? CustomerPhone { get; set; }

    public string? CustomerEmail { get; set; }

    public decimal Amount { get; set; }

    public string Currency { get; set; } = "USD";

    public string? Reason { get; set; }

    public string? PaymentReference { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string? BankName { get; set; }

    public string? AccountName { get; set; }

    public string? ProtectedRef { get; set; }

    public string? ProtectedKhqr { get; set; }

    public DateTimeOffset? AccountUpdatedAt { get; set; }
}

internal sealed class DisputeRow
{
    public Guid Id { get; set; }

    public Guid BookingId { get; set; }

    public Guid OpenedBy { get; set; }

    public string Reason { get; set; } = string.Empty;

    public string Status { get; set; } = "open";

    public string? Decision { get; set; }

    public decimal? RefundAmount { get; set; }

    public string? ProviderResponse { get; set; }

    public DateTimeOffset? ProviderRespondedAt { get; set; }

    public string? AdminNote { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? DecidedAt { get; set; }

    public string? Kind { get; set; }

    public DateTimeOffset? AnswerBy { get; set; }

    public bool? CustomerAgreed { get; set; }

    public string? CustomerResponse { get; set; }

    public string? Fault { get; set; }
}

internal sealed class EvidenceRow
{
    public Guid DisputeId { get; set; }

    public Guid UploaderId { get; set; }

    public string FileKey { get; set; } = string.Empty;
}

internal sealed class AdminDisputeRowData
{
    public Guid Id { get; set; }

    public Guid BookingId { get; set; }

    public string BookingCode { get; set; } = string.Empty;

    public string ServiceTitle { get; set; } = string.Empty;

    public string CustomerName { get; set; } = string.Empty;

    public string ProviderName { get; set; } = string.Empty;

    public decimal? Total { get; set; }

    public string Currency { get; set; } = "USD";

    public string Reason { get; set; } = string.Empty;

    public string? ProviderResponse { get; set; }

    public Guid CustomerId { get; set; }

    public Guid ProviderId { get; set; }

    public string? Kind { get; set; }

    public string? CustomerResponse { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

internal sealed class PayoutAccountRow
{
    public Guid ProviderId { get; set; }

    public Guid Id { get; set; }

    public string Type { get; set; } = "bank";

    public string BankName { get; set; } = string.Empty;

    public string AccountName { get; set; } = string.Empty;

    public string ProtectedRef { get; set; } = string.Empty;

    public string? ProtectedKhqr { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

internal sealed class PayoutRow
{
    public Guid Id { get; set; }

    public decimal Amount { get; set; }

    public string Currency { get; set; } = "USD";

    public string Reference { get; set; } = string.Empty;

    public DateTimeOffset PaidAt { get; set; }
}

internal sealed class PaidOutRow
{
    public Guid ProviderId { get; set; }

    public string Currency { get; set; } = "USD";

    public decimal Amount { get; set; }
}

internal sealed class PayeeRow
{
    public Guid ProviderId { get; set; }

    public string BusinessName { get; set; } = string.Empty;

    public string? Phone { get; set; }

    public DateTimeOffset? LastPaidAt { get; set; }
}
