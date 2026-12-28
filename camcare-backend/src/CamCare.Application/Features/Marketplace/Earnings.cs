using System.Globalization;
using CamCare.Application.Abstractions;
using CamCare.Application.Common;
using CamCare.Application.Features.Admin;
using CamCare.Application.Features.Bookings;
using CamCare.Domain;
using CamCare.Domain.Auth;

namespace CamCare.Application.Features.Marketplace;

/// <summary>
/// One paid booking from the provider's side of the money record: the earnings line written when the customer paid,
/// with the booking's code, status, total and commission.
/// </summary>
public sealed record EarningLine(
    Guid BookingId,
    string BookingCode,
    BookingStatus BookingStatus,
    decimal Total,
    decimal Commission,
    decimal Earnings,
    string Currency,
    DateTimeOffset PaidAt)
{
    /// <summary>
    /// When the job was completed, while the customer may still report a problem with it; null when they no longer can
    /// (a report was already decided) or the job is not a completed one. The payout waits for the report time to pass.
    /// </summary>
    public DateTimeOffset? ReportableSince { get; init; }
}

/// <summary>A provider's finished jobs in one currency, added up.</summary>
public sealed record EarnedSum(Guid ProviderId, string Currency, decimal Earned, decimal Released);

/// <summary>Reads a provider's earnings lines from the ledger (provider account, provider_earning credits).</summary>
public interface IEarningsSource
{
    /// <summary>What every provider earned on finished jobs. "Released" leaves out jobs completed after <paramref name="reportableSince"/>, which can still be reported.</summary>
    Task<IReadOnlyList<EarnedSum>> SumAsync(DateTimeOffset reportableSince, CancellationToken cancellationToken);

    Task<IReadOnlyList<EarningLine>> ListAsync(Guid providerId, CancellationToken cancellationToken);
}

/// <summary>Where the money of a paid booking stands for the provider.</summary>
public enum EarningState
{
    /// <summary>The job is finished and confirmed; the money is the provider's.</summary>
    Earned,

    /// <summary>Paid, but the job is not finished and confirmed yet (paid, in progress, or waiting for the customer).</summary>
    OnHold,

    /// <summary>A dispute or a cancellation after payment: CamCare is looking at it.</summary>
    UnderReview,

    /// <summary>The customer got the money back.</summary>
    Refunded,
}

public sealed record EarningsBalance(string Currency, decimal Earned, decimal OnHold, decimal UnderReview);

public sealed record EarningsMonth(string Month, string Currency, decimal Earnings, decimal Commission, int Jobs);

public sealed record EarningsItem(
    Guid BookingId,
    string BookingCode,
    string ServiceTitle,
    string CustomerName,
    EarningState State,
    BookingStatus BookingStatus,
    decimal Total,
    decimal Commission,
    decimal Earnings,
    string Currency,
    DateTimeOffset PaidAt);

/// <summary>
/// The earnings page: balances over all time, the last six months up to <see cref="Month"/>,
/// and every paid job of that month (by the day the customer paid, Cambodia time).
/// </summary>
public sealed record EarningsView(string Month, IReadOnlyList<EarningsBalance> Balances, IReadOnlyList<EarningsMonth> Months, IReadOnlyList<EarningsItem> Items);

/// <summary>A provider sees what they earned per job, CamCare's commission, and what is still on hold (UC-19).</summary>
public sealed class EarningsHandler(ICurrentUser user, IEarningsSource source, IBookingLabelSource labels, IClock clock)
{
    /// <summary>Months are counted in Cambodia time (UTC+7, no daylight saving).</summary>
    public static readonly TimeSpan Cambodia = TimeSpan.FromHours(7);

    public const int MonthsShown = 6;

    public async Task<Result<EarningsView>> HandleAsync(string? month, string? language, CancellationToken cancellationToken)
    {
        if (user.UserId is not { } providerId || !user.IsInRole(Roles.Provider))
        {
            return Result.Fail<EarningsView>(ErrorKind.Forbidden, "auth.provider_required", "Only providers can do this.");
        }

        var thisMonth = MonthOf(clock.UtcNow);
        var selected = thisMonth;
        if (!string.IsNullOrWhiteSpace(month))
        {
            if (!DateOnly.TryParseExact(month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
                || parsed > thisMonth || parsed.Year < 2020)
            {
                return Result.Fail<EarningsView>(ErrorKind.Validation, "earnings.month", "Choose a month like 2026-12, not in the future.");
            }

            selected = parsed;
        }

        var lines = await source.ListAsync(providerId, cancellationToken);

        var balances = lines
            .GroupBy(l => l.Currency, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new EarningsBalance(
                g.Key,
                g.Where(l => StateOf(l) == EarningState.Earned).Sum(l => l.Earnings),
                g.Where(l => StateOf(l) == EarningState.OnHold).Sum(l => l.Earnings),
                g.Where(l => StateOf(l) == EarningState.UnderReview).Sum(l => l.Earnings)))
            .ToList();

        // Six months ending at the selected one, with every currency the provider has been paid in (USD when none yet), zeros included.
        var currencies = lines.Select(l => l.Currency).Distinct(StringComparer.Ordinal).OrderBy(c => c, StringComparer.Ordinal).ToList();
        if (currencies.Count == 0)
        {
            currencies.Add("USD");
        }

        var counted = lines.Where(l => StateOf(l) != EarningState.Refunded).ToList();
        var months = Enumerable.Range(0, MonthsShown)
            .Select(i => selected.AddMonths(i - MonthsShown + 1))
            .SelectMany(m => currencies.Select(c =>
            {
                var inMonth = counted.Where(l => l.Currency == c && MonthOf(l.PaidAt) == m).ToList();
                return new EarningsMonth(Key(m), c, inMonth.Sum(l => l.Earnings), inMonth.Sum(l => l.Commission), inMonth.Count);
            }))
            .ToList();

        var monthLines = lines.Where(l => MonthOf(l.PaidAt) == selected).OrderByDescending(l => l.PaidAt).ToList();
        var names = monthLines.Count == 0
            ? new Dictionary<Guid, BookingLabel>()
            : await labels.GetAsync(monthLines.Select(l => l.BookingId).ToList(), providerId, language ?? "en", cancellationToken);
        var items = monthLines.Select(l =>
        {
            names.TryGetValue(l.BookingId, out var label);
            return new EarningsItem(l.BookingId, l.BookingCode, label?.ServiceTitle ?? l.BookingCode, label?.OtherPartyName ?? "Customer",
                StateOf(l), l.BookingStatus, l.Total, l.Commission, l.Earnings, l.Currency, l.PaidAt);
        }).ToList();

        return Result.Ok(new EarningsView(Key(selected), balances, months, items));
    }

    private static readonly string[] StatementHeader =
        ["Paid on", "Booking", "Service", "Customer", "Status", "Currency", "Customer paid", "CamCare fee", "Your earnings"];

    private static readonly string[] StatementHeaderKhmer =
        ["ថ្ងៃបង់ប្រាក់", "ការកក់", "សេវា", "អតិថិជន", "ស្ថានភាព", "រូបិយប័ណ្ណ", "អតិថិជនបានបង់", "ថ្លៃសេវា CamCare", "ប្រាក់ចំណូលរបស់អ្នក"];

    /// <summary>One month's paid jobs as a CSV file for the provider's own books: the same rows and amounts as the page.</summary>
    public async Task<Result<CsvFile>> StatementAsync(string? month, string? language, CancellationToken cancellationToken)
    {
        var view = await HandleAsync(month, language, cancellationToken);
        if (!view.IsSuccess)
        {
            return Guard.Fail<CsvFile>(view.Failure!);
        }

        var khmer = language == "km";
        var csv = new Csv(khmer ? StatementHeaderKhmer : StatementHeader);
        foreach (var i in view.Value!.Items.Reverse())
        {
            csv.Row(i.PaidAt.ToOffset(Cambodia).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), i.BookingCode, i.ServiceTitle, i.CustomerName,
                StateName(i.State, khmer), i.Currency, Amount(i.Total), Amount(i.Commission), Amount(i.Earnings));
        }

        return Result.Ok(new CsvFile($"camcare-earnings-{view.Value.Month}.csv", csv.ToBytes()));
    }

    private static string StateName(EarningState state, bool khmer) => state switch
    {
        EarningState.Earned => khmer ? "បានរកបាន" : "Earned",
        EarningState.OnHold => khmer ? "កំពុងរង់ចាំ" : "On hold",
        EarningState.UnderReview => khmer ? "កំពុងពិនិត្យ" : "Under review",
        _ => khmer ? "បានសងវិញ" : "Refunded",
    };

    private static string Amount(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>
    /// The state of one booking's earnings, from its status and what the provider keeps after any refund.
    /// A cancelled or refunded booking where the provider kept a share (a late cancellation) counts as earned.
    /// </summary>
    public static EarningState StateOf(EarningLine line) => line.BookingStatus switch
    {
        BookingStatus.Cancelled or BookingStatus.Refunded => line.Earnings > 0 ? EarningState.Earned : EarningState.Refunded,
        _ => StateOf(line.BookingStatus),
    };

    public static EarningState StateOf(BookingStatus status) => status switch
    {
        BookingStatus.Completed => EarningState.Earned,
        BookingStatus.Refunded => EarningState.Refunded,
        BookingStatus.Disputed or BookingStatus.Cancelled => EarningState.UnderReview,
        _ => EarningState.OnHold,
    };

    public static DateOnly MonthOf(DateTimeOffset moment)
    {
        var local = moment.ToOffset(Cambodia);
        return new DateOnly(local.Year, local.Month, 1);
    }

    private static string Key(DateOnly month) => month.ToString("yyyy-MM", CultureInfo.InvariantCulture);
}
