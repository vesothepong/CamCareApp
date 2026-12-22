using System.Globalization;
using System.Text.RegularExpressions;
using CamCare.Application.Abstractions;
using CamCare.Application.Common;
using CamCare.Application.Features.MoneySafety;
using CamCare.Domain.Bookings;
using CamCare.Domain.Payments;

namespace CamCare.Application.Features.Admin;

/// <summary>A commission rate and since when it applied, with who set it and why.</summary>
public sealed record CommissionChange(decimal RatePercent, DateTimeOffset Since, string? ChangedBy, string? Note);

/// <summary>The global commission rules, newest first. Writes go straight to the database.</summary>
public interface ISettingsStore
{
    Task<IReadOnlyList<CommissionChange>> GlobalCommissionHistoryAsync(DateTimeOffset now, int take, CancellationToken cancellationToken);

    Task AddGlobalCommissionAsync(decimal ratePercent, Guid adminId, string note, DateTimeOffset now, CancellationToken cancellationToken);
}

/// <summary>Where customers and providers get help: a Telegram account and an email, set in the server's settings, never a personal phone.</summary>
public sealed record SupportSettings(string? Telegram, string? Email, string? Hours)
{
    public static readonly SupportSettings None = new(null, null, null);

    private static readonly Regex TelegramName = new("^[A-Za-z][A-Za-z0-9_]{4,31}$", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    /// <summary>Cleans the configured values ("@CamCareSupport" becomes "CamCareSupport") and refuses ones that would show broken links.</summary>
    public static SupportSettings From(string? telegram, string? email, string? hours)
    {
        var name = string.IsNullOrWhiteSpace(telegram) ? null : telegram.Trim().TrimStart('@');
        if (name is not null && !TelegramName.IsMatch(name))
        {
            throw new InvalidOperationException("Support:Telegram must be a Telegram username (5 to 32 letters, digits or _), for example CamCareSupport.");
        }

        var mail = string.IsNullOrWhiteSpace(email) ? null : email.Trim().ToLowerInvariant();
        if (mail is not null && !Domain.Auth.User.IsValidEmail(mail))
        {
            throw new InvalidOperationException("Support:Email must be an email address.");
        }

        return new SupportSettings(name, mail, string.IsNullOrWhiteSpace(hours) ? null : hours.Trim());
    }
}

/// <summary>What the apps show on the Help screen. Nothing is shown when support is not set up yet.</summary>
public sealed record SupportView(bool Available, string? Telegram, string? TelegramUrl, string? Email, string? Hours);

public static class SupportInfo
{
    public static SupportView View(SupportSettings s) =>
        new(s.Telegram is not null || s.Email is not null, s.Telegram, s.Telegram is null ? null : $"https://t.me/{s.Telegram}", s.Email, s.Hours);
}

public sealed record PlatformSettingsView(
    decimal CommissionRate,
    DateTimeOffset? CommissionSince,
    IReadOnlyList<CommissionChange> CommissionHistory,
    int FreeCancelHours,
    decimal LateCancelFeePercent,
    string PayoutSchedule,
    SupportView Support)
{
    /// <summary>A completed job is paid out only after the time the customer has to report a problem.</summary>
    public int PayoutHoldDays { get; } = (int)Domain.Bookings.Booking.ReportWindow.TotalDays;
}

public sealed record CommissionRequest(decimal? RatePercent, string? Note);

/// <summary>
/// The admin's settings page. The commission rate can be changed: the new rate prices bookings accepted from now on, and
/// bookings already priced keep theirs. The cancellation rules and payout day are part of the published terms, so they are
/// shown here but changed only with a new version of the terms. Support contacts come from the server's settings.
/// </summary>
public sealed class PlatformSettingsHandler(ICurrentUser user, ISettingsStore store, SupportSettings support, IAuditLog audit, IUnitOfWork unitOfWork, IClock clock)
{
    public const decimal MaxRate = 50m;
    public const int HistoryShown = 10;

    public async Task<Result<PlatformSettingsView>> GetAsync(CancellationToken cancellationToken)
    {
        if (Marketplace.Guard.AdminWithMfa(user, out _) is { } denied)
        {
            return Marketplace.Guard.Fail<PlatformSettingsView>(denied);
        }

        var history = await store.GlobalCommissionHistoryAsync(clock.UtcNow, HistoryShown, cancellationToken);
        return Result.Ok(new PlatformSettingsView(
            history.Count > 0 ? history[0].RatePercent : CommissionPolicy.DefaultRatePercent,
            history.Count > 0 ? history[0].Since : null,
            history,
            (int)CancellationTerms.FreeUntilBeforeStart.TotalHours,
            CancellationTerms.LateFeePercent,
            ProviderPayoutHandler.Schedule,
            SupportInfo.View(support)));
    }

    public async Task<Result<PlatformSettingsView>> SetCommissionAsync(CommissionRequest request, CancellationToken cancellationToken)
    {
        if (Marketplace.Guard.AdminWithMfa(user, out var adminId) is { } denied)
        {
            return Marketplace.Guard.Fail<PlatformSettingsView>(denied);
        }

        if (request.RatePercent is not { } rate || rate < 0 || rate > MaxRate || decimal.Round(rate, 2) != rate)
        {
            return Result.Fail<PlatformSettingsView>(ErrorKind.Validation, "settings.rate",
                $"Give a rate from 0 to {MaxRate.ToString(CultureInfo.InvariantCulture)} percent, with at most 2 decimals.");
        }

        var note = request.Note?.Trim();
        if (note is null || note.Length < 3 || note.Length > 300)
        {
            return Result.Fail<PlatformSettingsView>(ErrorKind.Validation, "settings.note", "Say why the rate changes (3 to 300 characters): it is kept with the change.");
        }

        await store.AddGlobalCommissionAsync(rate, adminId, note, clock.UtcNow, cancellationToken);
        await audit.RecordAsync(adminId, "settings.commission_changed", "commission", null, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await GetAsync(cancellationToken);
    }
}
