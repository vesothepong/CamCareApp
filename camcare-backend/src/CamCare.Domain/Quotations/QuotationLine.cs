using CamCare.Domain.Common;

namespace CamCare.Domain.Quotations;

/// <summary>One priced line of a quotation. The amount is quantity times unit price, rounded to two decimals.</summary>
public sealed class QuotationLine : Entity
{
    private QuotationLine()
    {
    }

    public QuotationLine(LineKind kind, string description, decimal quantity, Money unitPrice)
    {
        if (string.IsNullOrWhiteSpace(description) || description.Trim().Length > 200)
        {
            throw new DomainException("quotation.line_description", "Every line needs a description of up to 200 characters.");
        }

        if (quantity <= 0 || quantity > 9999 || decimal.Round(quantity, 2) != quantity)
        {
            throw new DomainException("quotation.line_quantity", "The quantity must be more than zero, with at most two decimals.");
        }

        Kind = kind;
        Description = description.Trim();
        Quantity = quantity;
        UnitPriceAmount = unitPrice.Amount;
        Currency = unitPrice.Currency;
        AmountValue = unitPrice.Multiply(quantity).Amount;
    }

    public LineKind Kind { get; private set; }
    public string Description { get; private set; } = null!;
    public decimal Quantity { get; private set; }
    public decimal UnitPriceAmount { get; private set; }
    public decimal AmountValue { get; private set; }
    public string Currency { get; private set; } = "USD";

    public Money UnitPrice => new(UnitPriceAmount, Currency);

    public Money Amount => new(AmountValue, Currency);
}
