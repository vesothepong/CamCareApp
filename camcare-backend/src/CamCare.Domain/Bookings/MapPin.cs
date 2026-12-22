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

    /// <summary>Straight-line distance in kilometres (haversine), like distance_km in the database.</summary>
    public double DistanceKmTo(MapPin other)
    {
        const double earthRadiusKm = 6371.0088;
        static double Radians(decimal degrees) => (double)degrees * Math.PI / 180;
        var halfLat = Math.Sin(Radians(other.Latitude - Latitude) / 2);
        var halfLng = Math.Sin(Radians(other.Longitude - Longitude) / 2);
        var h = (halfLat * halfLat) + (Math.Cos(Radians(Latitude)) * Math.Cos(Radians(other.Latitude)) * halfLng * halfLng);
        return 2 * earthRadiusKm * Math.Asin(Math.Min(1, Math.Sqrt(h)));
    }

    /// <summary>A pin from two optional numbers: null when neither is given. One without the other is refused.</summary>
    public static MapPin? From(decimal? latitude, decimal? longitude) => (latitude, longitude) switch
    {
        ({ } lat, { } lng) => new MapPin(lat, lng),
        (null, null) => null,
        _ => throw new DomainException("booking.pin", "Give both a latitude and a longitude, or neither."),
    };
}
