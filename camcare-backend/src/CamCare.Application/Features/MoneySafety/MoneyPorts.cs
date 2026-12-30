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
    string? ProviderResponse, DateTimeOffset? ProviderRespondedAt, string? AdminNote, DateTimeOffset CreatedAt, DateTimeOffset? DecidedAt)
{
    /// <summary>What the provider reported (see <see cref="ProblemHandler"/>); null for a report by the customer.</summary>
    public ProblemKind? Kind { get; init; }

    /// <summary>Until when the customer is asked; afterwards an admin decides.</summary>
    public DateTimeOffset? AnswerBy { get; init; }

    public bool? CustomerAgreed { get; init; }

    public string? CustomerResponse { get; init; }

    public ProblemFault? Fault { get; init; }
}

/// <summary>A photo one side sent with a problem.</summary>
public sealed record DisputeEvidence(Guid DisputeId, Guid UploaderId, string FileKey);

/// <summary>Why a provider has a mark: they said they can't do a paid job, an admin decided it was their fault, or they did not come.</summary>
public enum MarkReason { CantDo, Decided, NoShow }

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
    decimal Total, string Currency, string Reason, string? ProviderResponse, DateTimeOffset CreatedAt)
{
    public Guid CustomerId { get; init; }

    public Guid ProviderId { get; init; }

    /// <summary>Nobody reported it: the app did, because nobody said if the job was done.</summary>
    public bool Automatic => Bookings.LateJobsHandler.IsAutomatic(Reason);

    /// <summary>Set when the provider reported it: then <c>Reason</c> is their side, and <c>CustomerResponse</c> the customer's. For <see cref="ProblemKind.NobodyCame"/> the customer did, and <c>ProviderResponse</c> is the provider's side.</summary>
    public ProblemKind? Kind { get; init; }

    /// <summary>Null when the customer did not answer in time.</summary>
    public string? CustomerResponse { get; init; }

    public string? ProviderPhotoUrl { get; init; }

    public string? CustomerPhotoUrl { get; init; }

    /// <summary>What the provider keeps if it was the customer's fault.</summary>
    public decimal ProviderKeeps { get; init; }

    /// <summary>The provider's marks in the last 30 days.</summary>
    public int RecentMarks { get; init; }
}

public sealed record Payee(Guid ProviderId, string BusinessName, string? Phone, DateTimeOffset? LastPaidAt);

/// <summary>All that was paid out to a provider in one currency.</summary>
public sealed record PaidOut(Guid ProviderId, string Currency, decimal Amount);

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
    Task<bool> ResolveDisputeAsync(Guid disputeId, DisputeDecision decision, decimal? refundAmount, Guid decidedBy, string? note, ProblemFault? fault, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>What an admin has to decide now. A provider's report waits here only once the customer said no, or did not answer in time; "nobody came" once the provider said they did.</summary>
    Task<IReadOnlyList<AdminDisputeRow>> ListOpenDisputesAsync(DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>Opens a problem that the other side is asked about. Null when the booking already has one open.</summary>
    Task<Guid?> OpenProblemAsync(Guid bookingId, Guid openedBy, ProblemKind kind, string text, DateTimeOffset answerBy, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>The customer's answer to it. False when they answered already, or it was decided.</summary>
    Task<bool> AnswerProblemAsync(Guid disputeId, bool agrees, string? text, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>Jobs where the customer said nobody came and the provider did not answer in time.</summary>
    Task<IReadOnlyList<Guid>> ListUnansweredNobodyCameAsync(DateTimeOffset now, int limit, CancellationToken cancellationToken);

    Task AddEvidenceAsync(Guid disputeId, Guid attachmentId, CancellationToken cancellationToken);

    Task<IReadOnlyList<DisputeEvidence>> ListEvidenceAsync(IReadOnlyCollection<Guid> disputeIds, CancellationToken cancellationToken);

    /// <summary>A mark on the provider's record, or two for not coming. A job counts once at most.</summary>
    Task AddMarkAsync(Guid providerId, Guid bookingId, Guid? disputeId, MarkReason reason, int points, Guid createdBy, DateTimeOffset now, CancellationToken cancellationToken);

    Task<bool> HasMarkAsync(Guid bookingId, CancellationToken cancellationToken);

    Task<int> CountMarksAsync(Guid providerId, DateTimeOffset since, CancellationToken cancellationToken);

    /// <summary>The customer's answer about money outside CamCare. False when they answered already.</summary>
    Task<bool> AddOutsidePaymentAsync(Guid bookingId, bool paid, decimal? amount, string? note, DateTimeOffset now, CancellationToken cancellationToken);

    Task<bool> HasOutsidePaymentAnswerAsync(Guid bookingId, CancellationToken cancellationToken);

    Task<PayoutAccountRecord?> FindPayoutAccountAsync(Guid providerId, CancellationToken cancellationToken);

    Task SavePayoutAccountAsync(Guid providerId, PayoutAccountType type, string bankName, string accountName, string accountNumber, string? khqr, DateTimeOffset now, CancellationToken cancellationToken);

    Task AddPayoutAsync(Guid providerId, Guid accountId, decimal amount, string currency, string reference, Guid adminId, DateTimeOffset now, CancellationToken cancellationToken);

    Task<IReadOnlyList<PayoutRecord>> ListPayoutsAsync(Guid providerId, CancellationToken cancellationToken);

    /// <summary>Providers who have earned anything, for the weekly payouts list.</summary>
    Task<IReadOnlyList<Payee>> ListPayeesAsync(CancellationToken cancellationToken);

    /// <summary>The payouts of every provider, added up.</summary>
    Task<IReadOnlyList<PaidOut>> SumPayoutsAsync(CancellationToken cancellationToken);

    /// <summary>The accounts of these providers; one without an account is left out.</summary>
    Task<IReadOnlyDictionary<Guid, PayoutAccountRecord>> FindPayoutAccountsAsync(IReadOnlyCollection<Guid> providerIds, CancellationToken cancellationToken);
}
