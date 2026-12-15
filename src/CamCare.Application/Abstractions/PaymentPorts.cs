using CamCare.Domain.Payments;

namespace CamCare.Application.Abstractions;

public interface IPaymentRepository
{
    Task AddAsync(Payment payment, CancellationToken cancellationToken);

    Task<Payment?> FindAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>The newest pending payment of a booking, if any.</summary>
    Task<Payment?> FindPendingForBookingAsync(Guid bookingId, CancellationToken cancellationToken);

    /// <summary>Pending payments, oldest first, so the checker can ask the gateway about them.</summary>
    Task<IReadOnlyList<Payment>> ListPendingAsync(int limit, CancellationToken cancellationToken);
}

/// <summary>What the gateway knows about one KHQR code.</summary>
public sealed record GatewayCheck(bool Paid, string? TransactionRef, decimal? Amount, string? Currency);

/// <summary>Asks the payment network whether a KHQR code was paid. Implemented by the Bakong client.</summary>
public interface IKhqrGateway
{
    Task<GatewayCheck> CheckAsync(string md5, CancellationToken cancellationToken);
}

/// <summary>Development only: pretends a customer paid a code, so the whole flow can be tried without real money.</summary>
public interface IPaymentSimulator
{
    void MarkPaid(string md5, decimal amount, string currency);
}

/// <summary>The merchant details printed into every KHQR code.</summary>
public sealed record KhqrMerchant(string BakongAccountId, string MerchantName, string MerchantCity);
