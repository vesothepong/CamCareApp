using CamCare.Domain.Common;

namespace CamCare.Domain.Bookings;

/// <summary>The exact place of a job on the map. CamCare works in Phnom Penh, so a pin outside the area is refused.</summary>
public readonly record struct MapPin
{
    public const decimal South = 11.30m;
    public const decimal North = 11.85m;
    public const decimal West = 104.60m;
    public const decimal East = 105.20m;

    public MapPin(decimal latitude, decimal longitude)
    {
        if (latitude is < South or > North || longitude is < West or > East)
        {
            throw new DomainException("booking.pin_outside", "That place is outside Phnom Penh. Move the pin to the address of the job.");
        }

        // Six decimals is about 10 cm, and what the database stores.
        Latitude = Math.Round(latitude, 6);
        Longitude = Math.Round(longitude, 6);
    }

    public decimal Latitude { get; }

    public decimal Longitude { get; }
}
