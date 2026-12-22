using CamCare.Domain.Bookings;
using CamCare.Domain.Common;

namespace CamCare.Domain.Scheduling;

/// <summary>
/// Where a provider works: a base on the map and how far they travel from it. The base is private; customers only see
/// a rounded distance.
/// </summary>
public sealed class WorkArea
{
    public const int MinRadiusKm = 1;
    public const int MaxRadiusKm = 20;

    private WorkArea()
    {
    }

    public Guid ProviderId { get; private set; }
    public decimal Latitude { get; private set; }
    public decimal Longitude { get; private set; }
    public int RadiusKm { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public MapPin Base => new(Latitude, Longitude);

    public static WorkArea Create(Guid providerId, MapPin place, int radiusKm, DateTimeOffset now)
    {
        var area = new WorkArea { ProviderId = providerId };
        area.Change(place, radiusKm, now);
        return area;
    }

    public void Change(MapPin place, int radiusKm, DateTimeOffset now)
    {
        if (radiusKm is < MinRadiusKm or > MaxRadiusKm)
        {
            throw new DomainException("area.radius", $"Choose a distance from {MinRadiusKm} to {MaxRadiusKm} km.");
        }

        // Three decimals is about 100 m: close enough to measure from, and it does not store the provider's exact home.
        Latitude = Math.Round(place.Latitude, 3);
        Longitude = Math.Round(place.Longitude, 3);
        RadiusKm = radiusKm;
        UpdatedAt = now;
    }
}

/// <summary>Whether a provider travels to a place. The same rule as search_providers in the database.</summary>
public static class Coverage
{
    /// <summary>
    /// With a base, only the distance counts. Without one, the provider's districts do; a provider who has set neither
    /// is not limited, and neither is a place whose district is not known.
    /// </summary>
    public static bool Serves(WorkArea? area, IReadOnlyCollection<string> districts, MapPin? place, string? district)
    {
        if (area is not null && place is { } pin)
        {
            return area.Base.DistanceKmTo(pin) <= area.RadiusKm;
        }

        return districts.Count == 0 || string.IsNullOrWhiteSpace(district)
            || districts.Contains(district.Trim(), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The distance as customers see it: whole kilometres, at least 1, so it does not give the base away.</summary>
    public static int RoundedKm(double distanceKm) => Math.Max(1, (int)Math.Round(distanceKm, MidpointRounding.AwayFromZero));
}
