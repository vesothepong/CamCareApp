namespace CamCare.Application.Features.MoneySafety;

/// <summary>How an admin settles a reported problem.</summary>
public enum DisputeDecision
{
    /// <summary>Everything goes back to the customer.</summary>
    Refund,

    /// <summary>Part goes back; the provider keeps the rest.</summary>
    PartialRefund,

    /// <summary>The job counts as done and the provider is paid as normal.</summary>
    Release,
}

public enum PayoutAccountType { Bank, Wallet }

/// <summary>A refund is owed until staff send it back (ABA, Bakong or bank) and mark it sent.</summary>
public enum RefundState { Pending, Sent }

public sealed record RefundRecord(
    Guid Id, Guid BookingId, Guid PaymentId, decimal Amount, string Currency, string? Reason, RefundState State,
    string? Reference, DateTimeOffset CreatedAt, DateTimeOffset? SentAt)
{
    /// <summary>Where it went, masked ("ABA •••• 6789"), when the customer had given an account.</summary>
    public string? SentTo { get; init; }
}

public sealed record DisputeRecord(
    Guid Id, Guid BookingId, Guid OpenedBy, string Reason, bool IsOpen, DisputeDecision? Decision, decimal? RefundAmount,
    string? ProviderResponse, DateTimeOffset? ProviderRespondedAt, string? AdminNote, DateTimeOffset CreatedAt, DateTimeOffset? DecidedAt);

/// <param name="AccountNumber">The full number: only staff who send payouts, and the store itself, ever see it whole.</param>
public sealed record PayoutAccountRecord(Guid Id, PayoutAccountType Type, string BankName, string AccountName, string AccountNumber, DateTimeOffset UpdatedAt)
{
    /// <summary>The provider's KHQR, for staff to scan; null when the account was typed in.</summary>
    public string? Khqr { get; init; }
}

/// <summary>Where a customer wants refunds sent.</summary>
/// <param name="AccountNumber">The full number (or a Bakong ID): only staff who send refunds, and the store itself, ever see it whole.</param>
public sealed record RefundAccountRecord(string BankName, string AccountName, string AccountNumber, DateTimeOffset UpdatedAt)
{
    /// <summary>The customer's KHQR, for staff to scan; null when the account was typed in.</summary>
    public string? Khqr { get; init; }
}

public sealed record PayoutRecord(Guid Id, decimal Amount, string Currency, string Reference, DateTimeOffset PaidAt);

public sealed record AdminRefundRow(
    Guid Id, Guid BookingId, string BookingCode, string CustomerName, string? CustomerPhone, string? CustomerEmail,
    decimal Amount, string Currency, string? Reason, string? PaymentReference, DateTimeOffset CreatedAt)
{
    /// <summary>Where to send it; null while the customer has not given an account.</summary>
    public RefundAccountRecord? Account { get; init; }

    /// <summary>A KHQR to that account with this refund's amount inside; null when the account can't be paid by KHQR.</summary>
    public string? PayKhqr { get; init; }
}

public sealed record AdminDisputeRow(
    Guid Id, Guid BookingId, string BookingCode, string ServiceTitle, string CustomerName, string ProviderName,
    decimal Total, string Currency, string Reason, string? ProviderResponse, DateTimeOffset CreatedAt);

public sealed record Payee(Guid ProviderId, string BusinessName, string? Phone, DateTimeOffset? LastPaidAt);

public sealed record PaidPayment(Guid Id, decimal Amount);

/// <summary>
/// A refund goes back on the payment it came from. A job with extra work was paid in more than one transfer, so a refund
/// larger than any one of them becomes several, each at most what that payment was.
/// </summary>
public static class RefundParts
{
    public static IReadOnlyList<(Guid PaymentId, decimal Amount)> Split(IReadOnlyList<PaidPayment> paid, decimal refund)
    {
        if (paid.FirstOrDefault(p => p.Amount >= refund) is { } covers)
        {
            return [(covers.Id, refund)];
        }

        var parts = new List<(Guid, decimal)>();
        foreach (var payment in paid)
        {
            var part = Math.Min(payment.Amount, refund - parts.Sum(p => p.Item2));
            if (part > 0)
            {
                parts.Add((payment.Id, part));
            }
        }

        return parts;
    }

    public static async Task AddRefundsAsync(this IMoneyStore money, Guid bookingId, IReadOnlyList<PaidPayment> paid, decimal refund, string currency, string reason, Guid? decidedBy, DateTimeOffset now, CancellationToken cancellationToken)
    {
        foreach (var (paymentId, amount) in Split(paid, refund))
        {
            await money.AddRefundAsync(bookingId, paymentId, amount, currency, reason, decidedBy, now, cancellationToken);
        }
    }
}

/// <summary>Refunds, disputes, payout accounts and payouts. Writes join the open unit of work's transaction.</summary>
public interface IMoneyStore
{
    /// <summary>The booking's payments that went through (succeeded, or since refunded): the job first, then its extra work.</summary>
    Task<IReadOnlyList<PaidPayment>> ListPaidPaymentsAsync(Guid bookingId, CancellationToken cancellationToken);

    Task AddRefundAsync(Guid bookingId, Guid paymentId, decimal amount, string currency, string reason, Guid? decidedBy, DateTimeOffset now, CancellationToken cancellationToken);

    Task<RefundRecord?> FindRefundAsync(Guid refundId, CancellationToken cancellationToken);

    Task<IReadOnlyList<RefundRecord>> ListRefundsAsync(Guid bookingId, CancellationToken cancellationToken);

    /// <summary>Marks a pending refund sent. False when it was not pending any more (sent already by someone else).</summary>
    Task<bool> MarkRefundSentAsync(Guid refundId, string reference, string? sentTo, Guid adminId, DateTimeOffset now, CancellationToken cancellationToken);

    Task<RefundAccountRecord?> FindRefundAccountAsync(Guid customerId, CancellationToken cancellationToken);

    Task SaveRefundAccountAsync(Guid customerId, string bankName, string accountName, string accountNumber, string? khqr, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>What has been sent back of this payment so far.</summary>
    Task<decimal> RefundedSoFarAsync(Guid paymentId, CancellationToken cancellationToken);

    Task<IReadOnlyList<AdminRefundRow>> ListRefundsToSendAsync(CancellationToken cancellationToken);

    /// <summary>Opens a dispute. Null when the booking already has one open.</summary>
    Task<Guid?> OpenDisputeAsync(Guid bookingId, Guid openedBy, string reason, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>The booking's latest dispute, open or resolved.</summary>
    Task<DisputeRecord?> FindDisputeForBookingAsync(Guid bookingId, CancellationToken cancellationToken);

    Task<DisputeRecord?> FindDisputeAsync(Guid disputeId, CancellationToken cancellationToken);

    Task<bool> RespondToDisputeAsync(Guid disputeId, string response, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>Records the decision. False when the dispute was not open any more.</summary>
    Task<bool> ResolveDisputeAsync(Guid disputeId, DisputeDecision decision, decimal? refundAmount, Guid adminId, string? note, DateTimeOffset now, CancellationToken cancellationToken);

    Task<IReadOnlyList<AdminDisputeRow>> ListOpenDisputesAsync(CancellationToken cancellationToken);

    Task<PayoutAccountRecord?> FindPayoutAccountAsync(Guid providerId, CancellationToken cancellationToken);

    Task SavePayoutAccountAsync(Guid providerId, PayoutAccountType type, string bankName, string accountName, string accountNumber, string? khqr, DateTimeOffset now, CancellationToken cancellationToken);

    Task AddPayoutAsync(Guid providerId, Guid accountId, decimal amount, string currency, string reference, Guid adminId, DateTimeOffset now, CancellationToken cancellationToken);

    Task<IReadOnlyList<PayoutRecord>> ListPayoutsAsync(Guid providerId, CancellationToken cancellationToken);

    /// <summary>Providers who have earned anything, for the weekly payouts list.</summary>
    Task<IReadOnlyList<Payee>> ListPayeesAsync(CancellationToken cancellationToken);
}
