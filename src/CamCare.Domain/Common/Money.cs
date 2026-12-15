namespace CamCare.Domain.Common;

/// <summary>An amount with a currency, rounded to two decimals the same way PostgreSQL rounds (halves away from zero).</summary>
public readonly record struct Money
{
    public decimal Amount { get; }
    public string Currency { get; }

    public Money(decimal amount, string currency)
    {
        if (currency is not { Length: 3 } || currency.Any(letter => letter is < 'A' or > 'Z'))
        {
            throw new DomainException("money.currency", "The currency must be a three-letter upper-case code.");
        }

        if (amount < 0)
        {
            throw new DomainException("money.negative", "An amount of money cannot be negative.");
        }

        Amount = decimal.Round(amount, 2, MidpointRounding.AwayFromZero);
        Currency = currency;
    }

    public static Money Zero(string currency) => new(0m, currency);

    public static Money operator +(Money left, Money right)
    {
        left.EnsureSameCurrency(right);
        return new Money(left.Amount + right.Amount, left.Currency);
    }

    public Money Multiply(decimal factor) => new(Amount * factor, Currency);

    /// <summary>A share of this amount, for example a 12 percent commission.</summary>
    public Money Percent(decimal ratePercent)
    {
        if (ratePercent is < 0 or > 100)
        {
            throw new DomainException("money.rate", "A percentage must be between 0 and 100.");
        }

        return new Money(Amount * ratePercent / 100m, Currency);
    }

    private void EnsureSameCurrency(Money other)
    {
        if (Currency != other.Currency)
        {
            throw new DomainException("money.mismatch", "Amounts in different currencies cannot be combined.");
        }
    }
}
