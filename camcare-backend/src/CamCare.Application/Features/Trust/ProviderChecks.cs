using CamCare.Application.Abstractions;
using CamCare.Application.Common;
using CamCare.Application.Features.Alerts;
using CamCare.Application.Features.Marketplace;
using CamCare.Application.Features.MoneySafety;
using CamCare.Domain;
using CamCare.Domain.Bookings;

namespace CamCare.Application.Features.Trust;

/// <summary>One mark on a provider's record: the job, why, and the words that were written about it.</summary>
public sealed record ProviderMark(Guid BookingId, string BookingCode, MarkReason Reason, string? Details, DateTimeOffset CreatedAt, int Points);

/// <summary>What the numbers of a provider's last 30 days say (or since an admin last checked them).</summary>
/// <param name="Finished">Agreed jobs that were done.</param>
/// <param name="Cancelled">Jobs that ended without work after the price was agreed or paid.</param>
/// <param name="PaidJobs">Paid jobs that were not cancelled, with their total and the parts in it.</param>
public sealed record ProviderFacts(
    Guid ProviderId, string BusinessName, int Finished, int Cancelled, int PaidJobs, decimal PaidTotal, decimal PartsTotal, int PaidOutside, int PriceComplaints);

/// <summary>A provider's average price in one category next to what other providers take there.</summary>
public sealed record PriceFacts(Guid ProviderId, string Category, int Jobs, decimal Average, int OtherJobs, int OtherProviders, decimal OtherAverage);

public sealed record PausedProvider(Guid ProviderId, string BusinessName, DateTimeOffset PausedAt);

public sealed record ReceiptPhoto(Guid BookingId, string BookingCode, string FileKey);

public enum WarningKind { ManyCancelled, MostlyParts, LowPrice, PaidOutside, PriceComplaints }

/// <summary>
/// Something an admin should look at. It proves nothing by itself, so it never changes anything for the provider.
/// <c>Count</c> of <c>Of</c> jobs; <c>Value</c> next to <c>Typical</c> for prices, or the parts of the total.
/// </summary>
public sealed record WarningSign(WarningKind Kind, int Count, int? Of = null, decimal? Value = null, decimal? Typical = null, string? Category = null);

/// <summary>When numbers become a warning sign. Few jobs say nothing, so each sign needs at least 3.</summary>
public static class WarningSigns
{
    public const int MinJobs = 3;
    public const int MinPaidOutside = 2;
    public const int MinOtherJobs = 5;
    public const int MinOtherProviders = 2;

    public static IReadOnlyList<WarningSign> For(ProviderFacts f, IEnumerable<PriceFacts> prices)
    {
        var signs = new List<WarningSign>();
        if (f.PaidOutside >= MinPaidOutside)
        {
            signs.Add(new WarningSign(WarningKind.PaidOutside, f.PaidOutside));
        }

        // At least half of the agreed jobs ended without work: maybe they were done for cash.
        if (f.Cancelled >= MinJobs && f.Cancelled * 2 >= f.Cancelled + f.Finished)
        {
            signs.Add(new WarningSign(WarningKind.ManyCancelled, f.Cancelled, f.Cancelled + f.Finished));
        }

        // Parts carry no commission, so writing labour as parts would hide it.
        if (f.PaidJobs >= MinJobs && f.PaidTotal > 0 && f.PartsTotal / f.PaidTotal >= 0.6m)
        {
            signs.Add(new WarningSign(WarningKind.MostlyParts, f.PaidJobs, null, f.PartsTotal, f.PaidTotal));
        }

        // Less than half of what others take: maybe the rest is paid outside.
        signs.AddRange(prices
            .Where(p => p.ProviderId == f.ProviderId && p.Jobs >= MinJobs && p.OtherJobs >= MinOtherJobs && p.OtherProviders >= MinOtherProviders && p.Average < p.OtherAverage / 2)
            .Select(p => new WarningSign(WarningKind.LowPrice, p.Jobs, null, decimal.Round(p.Average, 2), decimal.Round(p.OtherAverage, 2), p.Category)));

        if (f.PriceComplaints >= MinJobs)
        {
            signs.Add(new WarningSign(WarningKind.PriceComplaints, f.PriceComplaints));
        }

        return signs;
    }
}

public interface IProviderCheckStore
{
    /// <summary>
    /// Pauses the provider when they have <paramref name="limit"/> marks since <paramref name="since"/> and since an admin
    /// last checked them. True when this paused them now. Safe when two marks are given at the same moment.
    /// </summary>
    Task<bool> PauseIfNeededAsync(Guid providerId, int limit, DateTimeOffset since, DateTimeOffset now, CancellationToken cancellationToken);

    Task<bool> IsPausedAsync(Guid providerId, CancellationToken cancellationToken);

    /// <summary>The marks that count: since <paramref name="since"/> and since the last check, newest first.</summary>
    Task<IReadOnlyList<ProviderMark>> ListMarksAsync(Guid providerId, DateTimeOffset since, CancellationToken cancellationToken);

    /// <summary>Verified providers that are paused, the longest wait first.</summary>
    Task<IReadOnlyList<PausedProvider>> ListPausedAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<ProviderFacts>> ListFactsAsync(DateTimeOffset since, CancellationToken cancellationToken);

    Task<IReadOnlyList<PriceFacts>> ListPricesAsync(DateTimeOffset since, DateTimeOffset othersSince, CancellationToken cancellationToken);

    /// <summary>An admin has looked: the provider is shown again, and marks and signs count from now.</summary>
    Task AddCheckAsync(Guid providerId, Guid adminId, string note, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>The provider's newest receipt photos, for an admin who wonders about the parts.</summary>
    Task<IReadOnlyList<ReceiptPhoto>> ListReceiptsOfAsync(Guid providerId, int take, CancellationToken cancellationToken);

    Task<IReadOnlyList<ReceiptPhoto>> ListReceiptsAsync(Guid bookingId, CancellationToken cancellationToken);

    Task AddReceiptAsync(Guid bookingId, Guid attachmentId, DateTimeOffset now, CancellationToken cancellationToken);
}

/// <summary>
/// Gives a mark, and pauses the provider at the third one in 30 days. The caller opened the transaction; after it is saved,
/// <see cref="AnnounceAsync"/> tells the provider if they were paused.
/// </summary>
public sealed class ProviderMarks(IMoneyStore money, IProviderCheckStore checks, IAlerts alerts)
{
    public const int Limit = 3;

    /// <summary>Not coming, or saying it only after the job's time, counts double: the customer waited for nothing.</summary>
    public const int NoShowPoints = 2;
    public static readonly TimeSpan Period = TimeSpan.FromDays(30);

    private Guid? _paused;

    public async Task AddAsync(Booking booking, Guid? disputeId, MarkReason reason, Guid createdBy, DateTimeOffset now, CancellationToken cancellationToken, int points = 1)
    {
        await money.AddMarkAsync(booking.ProviderId, booking.Id, disputeId, reason, points, createdBy, now, cancellationToken);
        if (await checks.PauseIfNeededAsync(booking.ProviderId, Limit, now - Period, now, cancellationToken))
        {
            _paused = booking.ProviderId;
        }
    }

    public async Task AnnounceAsync(CancellationToken cancellationToken)
    {
        if (_paused is { } providerId)
        {
            _paused = null;
            await alerts.ProviderRecordAsync(providerId, paused: true, cancellationToken);
        }
    }
}

/// <summary>The provider's own record: the marks that count, and whether new customers can find them.</summary>
public sealed record ProviderRecordView(bool Paused, int Limit, IReadOnlyList<ProviderMark> Marks);

public sealed record ProviderCheckRow(Guid ProviderId, string BusinessName, DateTimeOffset? PausedAt, IReadOnlyList<ProviderMark> Marks, IReadOnlyList<WarningSign> Signs, IReadOnlyList<ReceiptLink> Receipts);

public sealed record ReceiptLink(Guid BookingId, string BookingCode, string Url);

/// <summary>
/// Providers an admin should look at: paused ones first (3 marks in 30 days), then those with warning signs. The admin either
/// writes what they found, which shows the provider again and starts counting afresh, or suspends the account.
/// </summary>
public sealed class ProviderCheckHandler(
    ICurrentUser user, IProviderDirectory directory, IProviderCheckStore checks, IFileStorage storage, IAuditLog audit, IUnitOfWork unitOfWork, IAlerts alerts, IClock clock)
{
    public const int MinNote = 3;
    public const int MaxNote = 300;
    public const int ReceiptsShown = 6;

    /// <summary>What others take is measured over a longer time, so it doesn't move with every job.</summary>
    public static readonly TimeSpan TypicalPeriod = TimeSpan.FromDays(90);

    public async Task<Result<ProviderRecordView>> MineAsync(CancellationToken cancellationToken)
    {
        var (denied, providerId) = await Guard.VerifiedProviderAsync(user, directory, cancellationToken);
        return denied is not null
            ? Guard.Fail<ProviderRecordView>(denied)
            : Result.Ok(new ProviderRecordView(
                await checks.IsPausedAsync(providerId, cancellationToken),
                ProviderMarks.Limit,
                await checks.ListMarksAsync(providerId, clock.UtcNow - ProviderMarks.Period, cancellationToken)));
    }

    public async Task<Result<IReadOnlyList<ProviderCheckRow>>> ListAsync(CancellationToken cancellationToken)
    {
        if (Guard.AdminWithMfa(user, out _) is { } denied)
        {
            return Guard.Fail<IReadOnlyList<ProviderCheckRow>>(denied);
        }

        var since = clock.UtcNow - ProviderMarks.Period;
        var paused = await checks.ListPausedAsync(cancellationToken);
        var prices = await checks.ListPricesAsync(since, clock.UtcNow - TypicalPeriod, cancellationToken);
        var signs = (await checks.ListFactsAsync(since, cancellationToken))
            .Select(f => (Facts: f, Signs: WarningSigns.For(f, prices)))
            .Where(x => x.Signs.Count > 0)
            .ToDictionary(x => x.Facts.ProviderId);

        var rows = new List<ProviderCheckRow>();
        foreach (var p in paused)
        {
            rows.Add(await RowAsync(p.ProviderId, p.BusinessName, p.PausedAt, signs.TryGetValue(p.ProviderId, out var s) ? s.Signs : [], since, cancellationToken));
        }

        foreach (var (facts, found) in signs.Values.Where(x => paused.All(p => p.ProviderId != x.Facts.ProviderId)).OrderByDescending(x => x.Signs.Count).ThenBy(x => x.Facts.BusinessName, StringComparer.Ordinal))
        {
            rows.Add(await RowAsync(facts.ProviderId, facts.BusinessName, null, found, since, cancellationToken));
        }

        return Result.Ok<IReadOnlyList<ProviderCheckRow>>(rows);
    }

    /// <summary>"I looked at it": with what the admin found, kept for the next time.</summary>
    public async Task<Result<IReadOnlyList<ProviderCheckRow>>> CheckedAsync(Guid providerId, string? note, CancellationToken cancellationToken)
    {
        if (Guard.AdminWithMfa(user, out var adminId) is { } denied)
        {
            return Guard.Fail<IReadOnlyList<ProviderCheckRow>>(denied);
        }

        var words = (note ?? string.Empty).Trim();
        if (words.Length is < MinNote or > MaxNote)
        {
            return Result.Fail<IReadOnlyList<ProviderCheckRow>>(ErrorKind.Validation, "check.note", $"Write what you found in {MinNote} to {MaxNote} characters.");
        }

        if (await directory.GetStatusAsync(providerId, cancellationToken) != ProviderStatus.Verified)
        {
            return Guard.NotFound<IReadOnlyList<ProviderCheckRow>>("provider");
        }

        var paused = await checks.IsPausedAsync(providerId, cancellationToken);
        await unitOfWork.CheckpointAsync(cancellationToken);
        await checks.AddCheckAsync(providerId, adminId, words, clock.UtcNow, cancellationToken);
        await audit.RecordAsync(adminId, paused ? "provider.shown_again" : "provider.checked", "user", providerId, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        if (paused)
        {
            await alerts.ProviderRecordAsync(providerId, paused: false, cancellationToken);
        }

        return await ListAsync(cancellationToken);
    }

    private async Task<ProviderCheckRow> RowAsync(Guid id, string name, DateTimeOffset? pausedAt, IReadOnlyList<WarningSign> signs, DateTimeOffset since, CancellationToken cancellationToken)
    {
        var receipts = signs.Any(s => s.Kind == WarningKind.MostlyParts) ? await checks.ListReceiptsOfAsync(id, ReceiptsShown, cancellationToken) : [];
        return new ProviderCheckRow(id, name, pausedAt, await checks.ListMarksAsync(id, since, cancellationToken), signs,
            receipts.Select(r => new ReceiptLink(r.BookingId, r.BookingCode, storage.GetReadUrl(r.FileKey, BookingMoneyHandler.PhotoLinkLifetime).ToString())).ToList());
    }
}
