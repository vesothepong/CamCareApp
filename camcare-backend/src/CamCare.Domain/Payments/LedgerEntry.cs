using CamCare.Domain.Common;

namespace CamCare.Domain.Payments;

/// <summary>
/// One line of the money record. Lines are only ever added, never changed. For each paid booking the debits equal the credits:
/// the gateway holds the total (debit), which is owed to the provider (their earnings) and the platform (its commission).
/// </summary>
public sealed class LedgerEntry : Entity
{
    private LedgerEntry()
    {
    }

    public LedgerAccount AccountType { get; private set; }
    public Guid? AccountId { get; private set; }
    public Guid? BookingId { get; private set; }
    public Guid? PaymentId { get; private set; }
    public LedgerEntryType EntryType { get; private set; }
    public LedgerDirection Direction { get; private set; }
    public decimal Amount { get; private set; }
    public string Currency { get; private set; } = "USD";
    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>The three lines for a succeeded booking payment: received, provider earnings, platform commission.</summary>
    public static IReadOnlyList<LedgerEntry> ForBookingPayment(Payment payment, Guid providerId, decimal commission, DateTimeOffset now)
    {
        if (payment.Status != PaymentStatus.Succeeded)
        {
            throw new DomainException("ledger.unpaid", "Only a succeeded payment is written to the ledger.");
        }

        if (commission < 0 || commission > payment.Amount)
        {
            throw new DomainException("ledger.commission", "The commission must be between zero and the amount paid.");
        }

        var lines = new List<LedgerEntry>
        {
            Line(LedgerAccount.Gateway, null, LedgerEntryType.CustomerPayment, LedgerDirection.Debit, payment.Amount),
            Line(LedgerAccount.Provider, providerId, LedgerEntryType.ProviderEarning, LedgerDirection.Credit, payment.Amount - commission),
            Line(LedgerAccount.Platform, null, LedgerEntryType.PlatformCommission, LedgerDirection.Credit, commission),
        };

        // The database refuses zero amounts, so a line of zero (no commission, or all commission) is left out.
        return lines.Where(l => l.Amount > 0).ToList();

        LedgerEntry Line(LedgerAccount account, Guid? accountId, LedgerEntryType type, LedgerDirection direction, decimal amount) => new()
        {
            AccountType = account,
            AccountId = accountId,
            BookingId = payment.BookingId,
            PaymentId = payment.Id,
            EntryType = type,
            Direction = direction,
            Amount = amount,
            Currency = payment.Currency,
            CreatedAt = now,
        };
    }

    /// <summary>
    /// A paid booking is cancelled: the provider's earning and CamCare's commission are taken back, the provider keeps
    /// any late-cancellation share, and the refund becomes money owed to the customer until staff send it.
    /// </summary>
    public static IReadOnlyList<LedgerEntry> ForCancellation(
        Guid bookingId, Guid paymentId, Guid customerId, Guid providerId, decimal earning, decimal commission, CancellationSplit split, DateTimeOffset now)
    {
        if (earning + commission != split.Refund + split.ProviderKeeps)
        {
            throw new DomainException("ledger.unbalanced", "A cancellation must move exactly what was paid.");
        }

        return Keep(
        [
            New(LedgerAccount.Provider, providerId, bookingId, paymentId, LedgerEntryType.Refund, LedgerDirection.Debit, earning, split.Currency, now),
            New(LedgerAccount.Platform, null, bookingId, paymentId, LedgerEntryType.Refund, LedgerDirection.Debit, commission, split.Currency, now),
            New(LedgerAccount.Provider, providerId, bookingId, paymentId, LedgerEntryType.ProviderEarning, LedgerDirection.Credit, split.ProviderKeeps, split.Currency, now),
            New(LedgerAccount.Customer, customerId, bookingId, paymentId, LedgerEntryType.Refund, LedgerDirection.Credit, split.Refund, split.Currency, now),
        ]);
    }

    /// <summary>An admin decided a refund on a dispute: it is taken from the provider and CamCare, and owed to the customer.</summary>
    public static IReadOnlyList<LedgerEntry> ForDisputeRefund(
        Guid bookingId, Guid paymentId, Guid customerId, Guid providerId, decimal fromProvider, decimal fromPlatform, string currency, DateTimeOffset now) =>
        Keep(
        [
            New(LedgerAccount.Provider, providerId, bookingId, paymentId, LedgerEntryType.Refund, LedgerDirection.Debit, fromProvider, currency, now),
            New(LedgerAccount.Platform, null, bookingId, paymentId, LedgerEntryType.Refund, LedgerDirection.Debit, fromPlatform, currency, now),
            New(LedgerAccount.Customer, customerId, bookingId, paymentId, LedgerEntryType.Refund, LedgerDirection.Credit, fromProvider + fromPlatform, currency, now),
        ]);

    /// <summary>Staff sent a refund back to the customer: the money leaves CamCare.</summary>
    public static IReadOnlyList<LedgerEntry> ForRefundSent(Guid bookingId, Guid paymentId, Guid customerId, decimal amount, string currency, DateTimeOffset now) =>
        Keep(
        [
            New(LedgerAccount.Customer, customerId, bookingId, paymentId, LedgerEntryType.Refund, LedgerDirection.Debit, amount, currency, now),
            New(LedgerAccount.Gateway, null, bookingId, paymentId, LedgerEntryType.Refund, LedgerDirection.Credit, amount, currency, now),
        ]);

    /// <summary>Staff paid a provider their earnings.</summary>
    public static IReadOnlyList<LedgerEntry> ForPayout(Guid providerId, decimal amount, string currency, DateTimeOffset now)
    {
        if (amount <= 0)
        {
            throw new DomainException("payout.amount", "A payout must be more than zero.");
        }

        return
        [
            New(LedgerAccount.Provider, providerId, null, null, LedgerEntryType.Payout, LedgerDirection.Debit, amount, currency, now),
            New(LedgerAccount.Gateway, null, null, null, LedgerEntryType.Payout, LedgerDirection.Credit, amount, currency, now),
        ];
    }

    // The database refuses zero amounts, so lines of zero are left out.
    private static List<LedgerEntry> Keep(List<LedgerEntry> lines) => lines.Where(l => l.Amount > 0).ToList();

    private static LedgerEntry New(LedgerAccount account, Guid? accountId, Guid? bookingId, Guid? paymentId, LedgerEntryType type, LedgerDirection direction, decimal amount, string currency, DateTimeOffset now)
    {
        if (amount < 0)
        {
            throw new DomainException("ledger.negative", "A ledger amount cannot be negative.");
        }

        return new()
        {
            AccountType = account,
            AccountId = accountId,
            BookingId = bookingId,
            PaymentId = paymentId,
            EntryType = type,
            Direction = direction,
            Amount = amount,
            Currency = currency,
            CreatedAt = now,
        };
    }
}
