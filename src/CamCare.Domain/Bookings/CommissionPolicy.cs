namespace CamCare.Domain.Bookings;

/// <summary>Which commission rate applies: a provider rule, then a category rule or override, then the global rule, then 12 percent.</summary>
public static class CommissionPolicy
{
    public const decimal DefaultRatePercent = 12m;

    public static decimal Resolve(decimal? providerRate, decimal? categoryRate, decimal? globalRate) =>
        providerRate ?? categoryRate ?? globalRate ?? DefaultRatePercent;
}
