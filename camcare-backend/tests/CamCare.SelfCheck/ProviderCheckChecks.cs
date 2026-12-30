using CamCare.Application.Features.MoneySafety;
using CamCare.Application.Features.Trust;
using CamCare.Domain;

/// <summary>When numbers become a warning sign, and when three marks pause a provider.</summary>
internal static class ProviderCheckChecks
{
    public static void Run(Action<string, Func<bool>> check)
    {
        var id = Guid.NewGuid();
        ProviderFacts Facts(int finished = 0, int cancelled = 0, int jobs = 0, decimal total = 0, decimal parts = 0, int outside = 0, int complaints = 0) =>
            new(id, "Cool Hands", finished, cancelled, jobs, total, parts, outside, complaints);
        PriceFacts Price(int jobs, decimal average, int otherJobs = 5, int others = 2, decimal otherAverage = 20m) => new(id, "Plumbing", jobs, average, otherJobs, others, otherAverage);
        bool Signs(ProviderFacts f, IEnumerable<PriceFacts> prices, params WarningKind[] expected) => WarningSigns.For(f, prices).Select(s => s.Kind).SequenceEqual(expected);

        check("signs: normal numbers give none", () => Signs(Facts(9, 2, 9, 200, 80, 1, 2), [Price(9, 15)]));
        check("signs: half of the agreed jobs cancelled, from 3 jobs", () =>
            Signs(Facts(3, 3), [], WarningKind.ManyCancelled) && Signs(Facts(4, 3), []) && Signs(Facts(0, 2), []));
        check("signs: 60% parts, from 3 paid jobs", () =>
            Signs(Facts(jobs: 3, total: 100, parts: 60), [], WarningKind.MostlyParts) && Signs(Facts(jobs: 3, total: 100, parts: 59), []) && Signs(Facts(jobs: 2, total: 100, parts: 90), []));
        check("signs: less than half of what others take, when enough others are known", () =>
            Signs(Facts(), [Price(3, 9.99m)], WarningKind.LowPrice) && Signs(Facts(), [Price(3, 10)]) && Signs(Facts(), [Price(2, 1)])
            && Signs(Facts(), [Price(3, 1, otherJobs: 4)]) && Signs(Facts(), [Price(3, 1, others: 1)]) && Signs(Facts(), [Price(3, 1) with { ProviderId = Guid.NewGuid() }]));
        check("signs: two customers paid outside, three complained about the price", () =>
            Signs(Facts(outside: 2, complaints: 3), [], WarningKind.PaidOutside, WarningKind.PriceComplaints));
        check("receipts: from more than $20 of parts", () => PartsReceipt.Limit("USD") == 20m && PartsReceipt.Limit("KHR") == 80_000m);
    }
}

/// <summary>Provider checks in memory, with the same rules as the SQL store. The numbers behind the signs are only in SQL.</summary>
internal sealed class MemProviderChecks(MemMarket market, MemMoneyStore money, MemAttachments attachments) : IProviderCheckStore
{
    private readonly List<(Guid ProviderId, DateTimeOffset At)> _checks = [];
    private readonly List<(Guid BookingId, Guid AttachmentId)> _receipts = [];

    public List<ProviderFacts> Facts { get; } = [];

    private IEnumerable<(Guid ProviderId, Guid BookingId, MarkReason Reason, DateTimeOffset At, int Points)> Counting(Guid providerId, DateTimeOffset since) =>
        money.Marks.Where(m => m.ProviderId == providerId && m.At >= since && _checks.All(c => c.ProviderId != providerId || m.At > c.At));

    public Task<bool> PauseIfNeededAsync(Guid providerId, int limit, DateTimeOffset since, DateTimeOffset now, CancellationToken ct) =>
        Task.FromResult(Counting(providerId, since).Sum(m => m.Points) >= limit && market.Paused.TryAdd(providerId, now));

    public Task<bool> IsPausedAsync(Guid providerId, CancellationToken ct) => Task.FromResult(market.Paused.ContainsKey(providerId));

    public Task<IReadOnlyList<ProviderMark>> ListMarksAsync(Guid providerId, DateTimeOffset since, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<ProviderMark>>(Counting(providerId, since).OrderByDescending(m => m.At)
            .Select(m => new ProviderMark(m.BookingId, market.Bookings.First(b => b.Id == m.BookingId).Code, m.Reason, null, m.At, m.Points)).ToList());

    public Task<IReadOnlyList<PausedProvider>> ListPausedAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<PausedProvider>>(market.Paused.Select(p => new PausedProvider(p.Key, market.Providers.All.First(x => x.Id == p.Key).BusinessName, p.Value)).ToList());

    public Task<IReadOnlyList<ProviderFacts>> ListFactsAsync(DateTimeOffset since, CancellationToken ct) => Task.FromResult<IReadOnlyList<ProviderFacts>>(Facts);

    public Task<IReadOnlyList<PriceFacts>> ListPricesAsync(DateTimeOffset since, DateTimeOffset othersSince, CancellationToken ct) => Task.FromResult<IReadOnlyList<PriceFacts>>([]);

    public Task AddCheckAsync(Guid providerId, Guid adminId, string note, DateTimeOffset now, CancellationToken ct)
    {
        _checks.Add((providerId, now));
        market.Paused.Remove(providerId);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<ReceiptPhoto>> ListReceiptsOfAsync(Guid providerId, int take, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<ReceiptPhoto>>(_receipts.Select(Photo).Where(r => market.Bookings.First(b => b.Id == r.BookingId).ProviderId == providerId).Take(take).ToList());

    public Task<IReadOnlyList<ReceiptPhoto>> ListReceiptsAsync(Guid bookingId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<ReceiptPhoto>>(_receipts.Where(r => r.BookingId == bookingId).Select(Photo).ToList());

    public Task AddReceiptAsync(Guid bookingId, Guid attachmentId, DateTimeOffset now, CancellationToken ct)
    {
        _receipts.Add((bookingId, attachmentId));
        return Task.CompletedTask;
    }

    private ReceiptPhoto Photo((Guid BookingId, Guid AttachmentId) r) =>
        new(r.BookingId, market.Bookings.First(b => b.Id == r.BookingId).Code, attachments.All.First(a => a.Id == r.AttachmentId).FileKey);
}
