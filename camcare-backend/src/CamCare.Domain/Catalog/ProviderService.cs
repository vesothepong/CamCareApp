using CamCare.Domain.Common;

namespace CamCare.Domain.Catalog;

/// <summary>Something a provider offers, with a booking type and a price. Deactivated, never deleted, so past bookings keep it.</summary>
public sealed class ProviderService : Entity
{
    public const int MinDurationMinutes = 30;
    public const int MaxDurationMinutes = 8 * 60;

    private ProviderService()
    {
    }

    public Guid ProviderId { get; private set; }
    public Guid CategoryId { get; private set; }
    public string TitleEn { get; private set; } = null!;
    public string? TitleKm { get; private set; }
    public string? Description { get; private set; }
    public BookingType BookingType { get; private set; }
    public PriceModel PriceModel { get; private set; }
    public decimal? BasePrice { get; private set; }
    public string Currency { get; private set; } = "USD";
    public int? DurationMinutes { get; private set; }
    public bool IsActive { get; private set; } = true;

    /// <summary>How long the slot is. A quote-based job without a set length is booked for an hour until a quotation sets the time.</summary>
    public TimeSpan SlotLength => TimeSpan.FromMinutes(DurationMinutes ?? 60);

    public static ProviderService Create(Guid providerId, Guid categoryId, string titleEn, string? titleKm, string? description, BookingType bookingType, decimal? basePrice, string currency, int? durationMinutes)
    {
        var service = new ProviderService { ProviderId = providerId, CategoryId = categoryId };
        service.Change(titleEn, titleKm, description, bookingType, basePrice, currency, durationMinutes);
        return service;
    }

    public void Change(string titleEn, string? titleKm, string? description, BookingType bookingType, decimal? basePrice, string currency, int? durationMinutes)
    {
        if (string.IsNullOrWhiteSpace(titleEn) || titleEn.Trim().Length > 150)
        {
            throw new DomainException("service.title", "Give a title of up to 150 characters.");
        }

        if (description is { Length: > 2000 })
        {
            throw new DomainException("service.description", "Keep the description under 2000 characters.");
        }

        if (durationMinutes is { } minutes && (minutes < MinDurationMinutes || minutes > MaxDurationMinutes || minutes % 15 != 0))
        {
            throw new DomainException("service.duration", "The duration must be between 30 minutes and 8 hours, in steps of 15 minutes.");
        }

        if (bookingType == BookingType.FixedPrice)
        {
            if (basePrice is not > 0)
            {
                throw new DomainException("service.price", "A fixed-price service needs a price above zero.");
            }

            if (durationMinutes is null)
            {
                throw new DomainException("service.duration_required", "A fixed-price service needs a duration so customers can pick a time.");
            }
        }

        // Validates the currency and rounds the price the same way the database does.
        var price = basePrice is { } value ? new Money(value, currency).Amount : (decimal?)null;

        TitleEn = titleEn.Trim();
        TitleKm = string.IsNullOrWhiteSpace(titleKm) ? null : titleKm.Trim();
        Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        BookingType = bookingType;
        PriceModel = bookingType == BookingType.FixedPrice ? PriceModel.Fixed : PriceModel.Quote;
        BasePrice = price;
        Currency = currency;
        DurationMinutes = durationMinutes;
    }

    public void Deactivate() => IsActive = false;

    public void Activate() => IsActive = true;
}
