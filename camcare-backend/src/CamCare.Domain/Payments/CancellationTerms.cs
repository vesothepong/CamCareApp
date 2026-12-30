using CamCare.Domain.Common;

namespace CamCare.Domain.Payments;

/// <summary>What happens to the money when a paid booking is cancelled.</summary>
/// <param name="Refund">What goes back to the customer.</param>
/// <param name="ProviderKeeps">What the provider keeps for a late cancellation, with no commission taken.</param>
/// <param name="FreeUntil">Until when the customer can cancel for a full refund (null when the job has no time yet).</param>
public sealed record CancellationSplit(decimal Refund, decimal ProviderKeeps, string Currency, DateTimeOffset? FreeUntil);

/// <summary>
/// CamCare's cancellation rules for a paid booking. The customer cancels for free until 3 hours before the job;
/// after that the provider keeps 20% for their time and the customer gets the rest back. When the provider cancels,
/// the customer always gets everything back.
/// </summary>
public static class CancellationTerms
{
    public static readonly TimeSpan FreeUntilBeforeStart = TimeSpan.FromHours(3);

    public const decimal LateFeePercent = 20m;

    public static CancellationSplit For(decimal total, string currency, DateTimeOffset? jobStart, bool byProvider, DateTimeOffset now, bool unconfirmed = false)
    {
        if (total <= 0)
        {
            throw new DomainException("refund.amount", "Only a booking with a price can be refunded.");
        }

        // The provider never said they are coming: leaving is not the customer's fault, however late.
        if (unconfirmed)
        {
            return new CancellationSplit(total, 0m, currency, null);
        }

        var freeUntil = jobStart - FreeUntilBeforeStart;
        if (byProvider || freeUntil is null || now <= freeUntil)
        {
            return new CancellationSplit(total, 0m, currency, freeUntil);
        }

        return CustomersFault(total, currency) with { FreeUntil = freeUntil };
    }

    /// <summary>The job fell through because of the customer: the provider keeps 20% for their time.</summary>
    public static CancellationSplit CustomersFault(decimal total, string currency)
    {
        var keeps = new Money(total, currency).Percent(LateFeePercent).Amount;
        return new CancellationSplit(total - keeps, keeps, currency, null);
    }

    /// <summary>
    /// Splits a refund between the provider's earning and CamCare's commission in proportion to how the payment was split,
    /// so a part refund costs both sides fairly. Returns (from provider, from platform).
    /// </summary>
    public static (decimal FromProvider, decimal FromPlatform) ShareOfRefund(decimal refund, decimal total, decimal commission, string currency)
    {
        if (refund <= 0 || refund > total)
        {
            throw new DomainException("refund.amount", "A refund must be more than zero and at most what was paid.");
        }

        var fromPlatform = commission <= 0 ? 0m : new Money(refund * commission / total, currency).Amount;
        return (refund - fromPlatform, fromPlatform);
    }
}
