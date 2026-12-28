using CamCare.Application.Abstractions;
using CamCare.Application.Features.Bookings;
using CamCare.Application.Features.Marketplace;
using CamCare.Domain;
using CamCare.Domain.Auth;

/// <summary>The provider's earnings page: states, balances, months in Cambodia time, and the month filter.</summary>
internal static class EarningsChecks
{
    public static void Run(Action<string, Func<bool>> check)
    {
        var provider = Guid.NewGuid();
        var now = new DateTimeOffset(2026, 12, 16, 3, 0, 0, TimeSpan.Zero); // 10:00 on 16 Dec in Phnom Penh

        EarningLine Line(BookingStatus status, decimal earnings, DateTimeOffset paidAt, string currency = "USD", decimal commission = 2m) =>
            new(Guid.NewGuid(), "CC-" + Random.Shared.Next(1000, 9999), status, earnings + commission, commission, earnings, currency, paidAt);

        var lines = new List<EarningLine>
        {
            Line(BookingStatus.Completed, 40m, now.AddDays(-2)),
            Line(BookingStatus.InProgress, 18m, now.AddHours(-3)),
            Line(BookingStatus.Disputed, 25m, now.AddDays(-5)),
            Line(BookingStatus.Refunded, 0m, now.AddDays(-6), commission: 0m), // fully refunded: the ledger leaves the provider nothing
            Line(BookingStatus.Completed, 60m, new DateTimeOffset(2026, 11, 30, 18, 0, 0, TimeSpan.Zero)), // 1 Dec, 01:00 in Phnom Penh
            Line(BookingStatus.Completed, 55m, new DateTimeOffset(2026, 11, 30, 16, 0, 0, TimeSpan.Zero)), // 30 Nov, 23:00 there
            Line(BookingStatus.Completed, 100000m, now.AddDays(-1), "KHR", 12000m),
        };

        EarningsHandler Handler(ICurrentUser? user = null) =>
            new(user ?? new TestUser(provider, [Roles.Provider]), new ListSource(lines), new NoLabels(), new StillClock(now));

        var view = Handler().HandleAsync(null, "en", CancellationToken.None).GetAwaiter().GetResult().Value!;
        var usd = view.Balances.Single(b => b.Currency == "USD");

        check("earnings: the current Cambodia month is shown by default", () => view.Month == "2026-12");
        check("earnings: only finished jobs count as earned", () => usd.Earned == 40m + 60m + 55m);
        check("earnings: a paid job still in progress is on hold", () => usd.OnHold == 18m);
        check("earnings: a disputed job is under review, a refunded one is left out", () => usd.UnderReview == 25m);
        check("earnings: each currency has its own balance", () => view.Balances.Single(b => b.Currency == "KHR").Earned == 100000m);
        check("earnings: a payment at 01:00 on 1 Dec Cambodia time belongs to December", () =>
            view.Months.Single(m => m.Month == "2026-12" && m.Currency == "USD") is { Jobs: 4, Earnings: 40m + 18m + 25m + 60m });
        check("earnings: a payment at 23:00 on 30 Nov Cambodia time belongs to November", () =>
            view.Months.Single(m => m.Month == "2026-11" && m.Currency == "USD") is { Jobs: 1, Earnings: 55m });
        check("earnings: six months per currency, empty ones as zero", () =>
            view.Months.Count == 12 && view.Months[0].Month == "2026-07" && view.Months.Single(m => m.Month == "2026-08" && m.Currency == "USD").Jobs == 0);
        check("earnings: the month's jobs are listed newest first, refunded ones included", () =>
            view.Items.Count == 6 && view.Items[0].State == EarningState.OnHold && view.Items.Any(i => i.State == EarningState.Refunded));

        var november = Handler().HandleAsync("2026-11", "en", CancellationToken.None).GetAwaiter().GetResult().Value!;
        check("earnings: another month can be chosen", () => november.Month == "2026-11" && november.Items.Count == 1 && november.Months[^1].Month == "2026-11");

        check("earnings: a future month is refused", () =>
            Handler().HandleAsync("2027-01", "en", CancellationToken.None).GetAwaiter().GetResult().Failure?.Code == "earnings.month");
        check("earnings: a badly written month is refused", () =>
            Handler().HandleAsync("12-2026", "en", CancellationToken.None).GetAwaiter().GetResult().Failure?.Code == "earnings.month");
        check("earnings: a customer cannot see the page", () =>
            Handler(new TestUser(provider, [Roles.Customer])).HandleAsync(null, "en", CancellationToken.None).GetAwaiter().GetResult().Failure?.Code == "auth.provider_required");

        // ---- The monthly statement ----
        string Csv(string? month, string language) =>
            System.Text.Encoding.UTF8.GetString(Handler().StatementAsync(month, language, CancellationToken.None).GetAwaiter().GetResult().Value!.Content);
        var statement = Csv(null, "en").TrimStart('\uFEFF').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        check("statement: one row per paid job of the month, oldest first, dated in Cambodia time", () =>
            statement.Length == 1 + view.Items.Count && statement[0].StartsWith("Paid on,Booking,Service", StringComparison.Ordinal) && statement[1].StartsWith("2026-12-01,", StringComparison.Ordinal));
        check("statement: the amounts are the page's", () => statement[1].EndsWith(",Earned,USD,62.00,2.00,60.00", StringComparison.Ordinal));
        check("statement: in Khmer when asked", () => Csv(null, "km").Contains("ប្រាក់ចំណូលរបស់អ្នក", StringComparison.Ordinal));
        check("statement: the file is named after the month", () =>
            Handler().StatementAsync("2026-11", "en", CancellationToken.None).GetAwaiter().GetResult().Value!.FileName == "camcare-earnings-2026-11.csv");
        check("statement: a future month and a customer are refused", () =>
            Handler().StatementAsync("2027-01", "en", CancellationToken.None).GetAwaiter().GetResult().Failure?.Code == "earnings.month"
            && Handler(new TestUser(provider, [Roles.Customer])).StatementAsync(null, "en", CancellationToken.None).GetAwaiter().GetResult().Failure?.Code == "auth.provider_required");

        var empty = new EarningsHandler(new TestUser(Guid.NewGuid(), [Roles.Provider]), new ListSource([]), new NoLabels(), new StillClock(now))
            .HandleAsync(null, "en", CancellationToken.None).GetAwaiter().GetResult().Value!;
        check("earnings: a new provider sees six empty USD months", () => empty.Balances.Count == 0 && empty.Months.Count == 6 && empty.Months.All(m => m.Currency == "USD" && m.Jobs == 0));
    }

    private sealed class ListSource(IReadOnlyList<EarningLine> lines) : IEarningsSource
    {
        public Task<IReadOnlyList<EarnedSum>> SumAsync(DateTimeOffset reportableSince, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<EarningLine>> ListAsync(Guid providerId, CancellationToken cancellationToken) => Task.FromResult(lines);
    }

    private sealed class NoLabels : IBookingLabelSource
    {
        public Task<IReadOnlyDictionary<Guid, BookingLabel>> GetAsync(IReadOnlyCollection<Guid> bookingIds, Guid viewerId, string language, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<Guid, BookingLabel>>(new Dictionary<Guid, BookingLabel>());
    }

    private sealed class StillClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow => now;
    }
}
