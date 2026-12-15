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
}
