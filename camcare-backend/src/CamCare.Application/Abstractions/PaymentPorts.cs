using CamCare.Domain.Payments;

namespace CamCare.Application.Abstractions;

public interface IPaymentRepository
{
    Task AddAsync(Payment payment, CancellationToken cancellationToken);

    Task<Payment?> FindAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>The newest pending payment of the job itself, if any.</summary>
    Task<Payment?> FindPendingForBookingAsync(Guid bookingId, CancellationToken cancellationToken);

    /// <summary>The newest pending payment of an extra, if any.</summary>
    Task<Payment?> FindPendingForExtraAsync(Guid extraWorkId, CancellationToken cancellationToken);

    /// <summary>Pending payments, oldest first, so the checker can ask the gateway about them.</summary>
    Task<IReadOnlyList<Payment>> ListPendingAsync(int limit, CancellationToken cancellationToken);

    Task AddEventAsync(PaymentEvent paymentEvent, CancellationToken cancellationToken);

    Task AddLedgerEntriesAsync(IEnumerable<LedgerEntry> entries, CancellationToken cancellationToken);
}

/// <summary>
/// What the gateway knows about one KHQR code. For a paid code: the gateway's transaction reference, the amount and currency
/// that arrived, the account it was paid to, and the raw answer (kept in payment_events).
/// </summary>
public sealed record GatewayCheck(bool Paid, string? TransactionRef, decimal? Amount, string? Currency, string? ToAccount = null, string? RawJson = null)
{
    public static readonly GatewayCheck NotPaid = new(false, null, null, null);

    /// <summary>The gateway was not asked this time (to spare its daily limit), so nothing new is known.</summary>
    public static readonly GatewayCheck NotAsked = new(false, null, null, null) { Asked = false };

    public bool Asked { get; private init; } = true;
}

/// <summary>The gateway could not answer (network, expired token, outage). The payment stays pending and is asked again later.</summary>
public sealed class GatewayUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Asks the payment network whether a KHQR code was paid. Implemented by the Bakong client.</summary>
public interface IKhqrGateway
{
    /// <summary>An MD5 no code has, to see whether the gateway answers.</summary>
    const string UnusedMd5 = "00000000000000000000000000000000";

    Task<GatewayCheck> CheckAsync(string md5, CancellationToken cancellationToken);

    /// <summary>With lastLook the gateway is really asked, because the payment is closed when the answer is "not paid".</summary>
    Task<GatewayCheck> CheckAsync(string md5, bool lastLook, CancellationToken cancellationToken) => CheckAsync(md5, cancellationToken);

    /// <summary>Throws <see cref="GatewayUnavailableException"/> when a new payment could not be confirmed now.</summary>
    Task EnsureReadyAsync(CancellationToken cancellationToken) => CheckAsync(UnusedMd5, cancellationToken);
}

/// <summary>Development only: pretends a customer paid a code, so the whole flow can be tried without real money.</summary>
public interface IPaymentSimulator
{
    void MarkPaid(string md5, decimal amount, string currency);
}

/// <summary>The merchant details printed into every KHQR code.</summary>
public sealed record KhqrMerchant(string BakongAccountId, string MerchantName, string MerchantCity);
