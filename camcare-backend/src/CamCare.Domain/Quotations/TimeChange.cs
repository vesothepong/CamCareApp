namespace CamCare.Domain.Quotations;

/// <summary>
/// A price that waits for the customer's answer and is for another time than they expect. The apps show it large, because a
/// customer who only looks at the price would miss it.
/// </summary>
/// <param name="From">The time the customer knows: the one on the last price, or else the one they asked for.</param>
/// <param name="SamePrice">Only the time changed: the last price had the same total.</param>
public sealed record TimeChange(DateTimeOffset From, bool SamePrice)
{
    /// <param name="version">The price to look at.</param>
    /// <param name="previous">The price it replaced, if any.</param>
    /// <param name="asked">The time the customer asked for. It stays on the booking until they accept a price.</param>
    public static TimeChange? For(QuotationVersion version, QuotationVersion? previous, DateTimeOffset? asked)
    {
        if (version is not { Status: QuotationStatus.Pending, ProposedStart: { } start })
        {
            return null;
        }

        // A later price for the same new time still counts: the customer never said yes to that time.
        DateTimeOffset? from = previous?.ProposedStart is { } last && last != start ? last
            : asked is { } wanted && wanted != start ? wanted
            : null;
        return from is { } known ? new TimeChange(known, previous is not null && previous.Total == version.Total) : null;
    }
}
