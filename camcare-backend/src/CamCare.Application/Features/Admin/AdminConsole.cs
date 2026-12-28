using System.Globalization;
using CamCare.Application.Abstractions;
using CamCare.Application.Common;
using CamCare.Domain;
using CamCare.Domain.Auth;

namespace CamCare.Application.Features.Admin;

public sealed record AdminPage<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize);

public sealed record AdminBookingRow(
    Guid Id, string Code, BookingStatus Status, BookingType BookingType, string ServiceTitle,
    Guid CustomerId, string CustomerName, Guid ProviderId, string ProviderName,
    DateTimeOffset? ScheduledStart, decimal? Total, string Currency, DateTimeOffset CreatedAt);

public sealed record AdminPaymentRow(
    Guid Id, Guid BookingId, string BookingCode, PaymentMethod Method, PaymentStatus Status, decimal Amount, string Currency,
    decimal? Commission, string? GatewayRef, string CustomerName, string ProviderName, DateTimeOffset CreatedAt, DateTimeOffset? PaidAt);

public sealed record AdminUserRow(
    Guid Id, string DisplayName, string? Phone, string? Email, IReadOnlyList<UserRole> Roles, UserStatus Status,
    ProviderStatus? ProviderStatus, string? BusinessName, DateTimeOffset CreatedAt);

public sealed record AdminBookingQuery(string? Search, BookingStatus? Status, int Page, int PageSize);

public sealed record AdminPaymentQuery(string? Search, PaymentStatus? Status, int Page, int PageSize);

public sealed record AdminUserQuery(string? Search, UserRole? Role, UserStatus? Status, int Page, int PageSize);

/// <summary>A booking reduced to what the overview counts.</summary>
public sealed record BookingFact(BookingStatus Status, DateTimeOffset CreatedAt)
{
    /// <summary>For a request that waits for the provider: when it expires.</summary>
    public DateTimeOffset? RespondBy { get; init; }
}

/// <summary>A successful payment reduced to what the overview adds up.</summary>
public sealed record PaymentFact(decimal Amount, string Currency, decimal Commission, DateTimeOffset PaidAt);

public sealed record UserCounts(int Customers, int VerifiedProviders, int NewSince);

/// <summary>
/// Read-only questions the admin console asks across all users, bookings and payments. Searches match a booking code,
/// a name, a phone number or an email, ignoring case.
/// </summary>
public interface IAdminQueries
{
    Task<(IReadOnlyList<AdminBookingRow> Items, int Total)> BookingsAsync(AdminBookingQuery query, CancellationToken cancellationToken);

    Task<(IReadOnlyList<AdminPaymentRow> Items, int Total)> PaymentsAsync(AdminPaymentQuery query, CancellationToken cancellationToken);

    Task<(IReadOnlyList<AdminUserRow> Items, int Total)> UsersAsync(AdminUserQuery query, CancellationToken cancellationToken);

    /// <summary>How many bookings are in each status right now.</summary>
    Task<IReadOnlyDictionary<BookingStatus, int>> BookingCountsAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<BookingFact>> BookingsCreatedSinceAsync(DateTimeOffset since, CancellationToken cancellationToken);

    Task<IReadOnlyList<PaymentFact>> PaymentsPaidSinceAsync(DateTimeOffset since, CancellationToken cancellationToken);

    Task<UserCounts> UserCountsAsync(DateTimeOffset newSince, CancellationToken cancellationToken);

    Task<AdminUserRow?> UserAsync(Guid userId, CancellationToken cancellationToken);
}

public sealed record MoneyTotals(string Currency, decimal PaidToday, decimal Paid7Days, decimal Paid30Days, decimal Commission30Days, int Payments30Days);

public sealed record DayStat(string Day, string Currency, decimal Paid, decimal Commission, int Bookings);

public sealed record AttentionCounts(int PendingApplications, int LateRequests, int Disputes, int AwaitingConfirmation, int PaymentPending, int OpenReports, int PayoutsDue, int ProviderChecks, int RefundsToSend);

public sealed record AdminOverview(
    AttentionCounts Attention,
    IReadOnlyDictionary<BookingStatus, int> BookingsByStatus,
    int ActiveBookings,
    int BookingsToday,
    IReadOnlyList<MoneyTotals> Money,
    IReadOnlyList<DayStat> Days,
    UserCounts Users,
    DateTimeOffset GeneratedAt);

internal static class AdminGuard
{
    public static bool IsAdmin(ICurrentUser user) => user.UserId is not null && user.IsInRole(Roles.Admin) && user.HasAuthMethod(AuthMethods.Mfa);

    public static Result<T> Denied<T>() =>
        Result.Fail<T>(ErrorKind.Forbidden, "auth.admin_mfa_required", "An admin signed in with a second factor is required.");

    public static (int Page, int PageSize) Paging(int? page, int? pageSize) => (Math.Max(1, page ?? 1), Math.Clamp(pageSize ?? 25, 1, 50));

    public static string? Search(string? search) => string.IsNullOrWhiteSpace(search) ? null : search.Trim()[..Math.Min(search.Trim().Length, 100)];
}

/// <summary>The admin home: what needs attention, money in, bookings in motion and the last 14 days (UC-20).</summary>
public sealed class AdminOverviewHandler(ICurrentUser user, IAdminQueries queries, IProviderApplicationRepository applications, Trust.ITrustStore trust, MoneySafety.AdminMoneyHandler moneyQueue, Trust.ProviderCheckHandler checks, IClock clock)
{
    public static readonly TimeSpan Cambodia = TimeSpan.FromHours(7);

    /// <summary>A request that expires this soon needs attention: the provider was reminded and still has not answered.</summary>
    public static readonly TimeSpan ExpiresSoon = TimeSpan.FromMinutes(30);

    public const int DaysShown = 14;

    private static readonly BookingStatus[] Active =
    [
        BookingStatus.Requested, BookingStatus.Accepted, BookingStatus.InspectionScheduled, BookingStatus.Quoted,
        BookingStatus.PaymentPending, BookingStatus.Paid, BookingStatus.InProgress, BookingStatus.AwaitingConfirmation,
    ];

    public async Task<Result<AdminOverview>> HandleAsync(CancellationToken cancellationToken)
    {
        if (!AdminGuard.IsAdmin(user))
        {
            return AdminGuard.Denied<AdminOverview>();
        }

        var now = clock.UtcNow;
        var today = DayOf(now);
        var startOfToday = new DateTimeOffset(today.ToDateTime(TimeOnly.MinValue), Cambodia);
        var since30 = startOfToday.AddDays(-29);
        var since14 = startOfToday.AddDays(-(DaysShown - 1));
        var since7 = startOfToday.AddDays(-6);

        // The database only takes UTC times (Npgsql refuses an offset like +07:00), so the queries get UTC.
        var counts = await queries.BookingCountsAsync(cancellationToken);
        var created = await queries.BookingsCreatedSinceAsync(since30.ToUniversalTime(), cancellationToken);
        var paid = await queries.PaymentsPaidSinceAsync(since30.ToUniversalTime(), cancellationToken);
        var users = await queries.UserCountsAsync(since7.ToUniversalTime(), cancellationToken);
        var pending = await applications.ListPendingAsync(cancellationToken);

        int Count(BookingStatus s) => counts.TryGetValue(s, out var n) ? n : 0;

        // Only the problems an admin has to decide: not those where the customer still has time to answer the provider.
        var waiting = (await moneyQueue.GetAsync(cancellationToken)).Value;
        var attention = new AttentionCounts(
            pending.Count,
            created.Count(b => b.RespondBy is { } by && by - now <= ExpiresSoon),
            waiting?.Disputes.Count ?? 0,
            Count(BookingStatus.AwaitingConfirmation),
            Count(BookingStatus.PaymentPending),
            await trust.CountOpenReportsAsync(cancellationToken),
            waiting?.Payouts.Count ?? 0,
            (await checks.ListAsync(cancellationToken)).Value?.Count ?? 0,
            waiting?.Refunds.Count ?? 0);

        var currencies = paid.Select(p => p.Currency).Distinct(StringComparer.Ordinal).OrderBy(c => c, StringComparer.Ordinal).ToList();
        if (currencies.Count == 0)
        {
            currencies.Add("USD");
        }

        var money = currencies.Select(c =>
        {
            var mine = paid.Where(p => p.Currency == c).ToList();
            return new MoneyTotals(
                c,
                mine.Where(p => p.PaidAt >= startOfToday).Sum(p => p.Amount),
                mine.Where(p => p.PaidAt >= since7).Sum(p => p.Amount),
                mine.Sum(p => p.Amount),
                mine.Sum(p => p.Commission),
                mine.Count);
        }).ToList();

        var days = Enumerable.Range(0, DaysShown)
            .Select(i => today.AddDays(i - DaysShown + 1))
            .SelectMany(d => currencies.Select(c =>
            {
                var onDay = paid.Where(p => p.Currency == c && DayOf(p.PaidAt) == d).ToList();
                return new DayStat(
                    d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    c,
                    onDay.Sum(p => p.Amount),
                    onDay.Sum(p => p.Commission),
                    created.Count(b => DayOf(b.CreatedAt) == d));
            }))
            .Where(s => s.Currency == currencies[0] || s.Paid > 0)
            .ToList();

        return Result.Ok(new AdminOverview(
            attention,
            counts,
            Active.Sum(Count),
            created.Count(b => b.CreatedAt >= startOfToday),
            money,
            days,
            users,
            now));
    }

    private static DateOnly DayOf(DateTimeOffset moment) => DateOnly.FromDateTime(moment.ToOffset(Cambodia).DateTime);
}

/// <summary>Lists for the admin console: every booking, payment and user, searchable and paged.</summary>
public sealed class AdminListsHandler(ICurrentUser user, IAdminQueries queries)
{
    public async Task<Result<AdminPage<AdminBookingRow>>> BookingsAsync(string? search, BookingStatus? status, int? page, int? pageSize, CancellationToken cancellationToken)
    {
        if (!AdminGuard.IsAdmin(user))
        {
            return AdminGuard.Denied<AdminPage<AdminBookingRow>>();
        }

        var (p, size) = AdminGuard.Paging(page, pageSize);
        var (items, total) = await queries.BookingsAsync(new AdminBookingQuery(AdminGuard.Search(search), status, p, size), cancellationToken);
        return Result.Ok(new AdminPage<AdminBookingRow>(items, total, p, size));
    }

    public async Task<Result<AdminPage<AdminPaymentRow>>> PaymentsAsync(string? search, PaymentStatus? status, int? page, int? pageSize, CancellationToken cancellationToken)
    {
        if (!AdminGuard.IsAdmin(user))
        {
            return AdminGuard.Denied<AdminPage<AdminPaymentRow>>();
        }

        var (p, size) = AdminGuard.Paging(page, pageSize);
        var (items, total) = await queries.PaymentsAsync(new AdminPaymentQuery(AdminGuard.Search(search), status, p, size), cancellationToken);
        return Result.Ok(new AdminPage<AdminPaymentRow>(items, total, p, size));
    }

    public async Task<Result<AdminPage<AdminUserRow>>> UsersAsync(string? search, UserRole? role, UserStatus? status, int? page, int? pageSize, CancellationToken cancellationToken)
    {
        if (!AdminGuard.IsAdmin(user))
        {
            return AdminGuard.Denied<AdminPage<AdminUserRow>>();
        }

        var (p, size) = AdminGuard.Paging(page, pageSize);
        var (items, total) = await queries.UsersAsync(new AdminUserQuery(AdminGuard.Search(search), role, status, p, size), cancellationToken);
        return Result.Ok(new AdminPage<AdminUserRow>(items, total, p, size));
    }
}

/// <summary>
/// Suspends or reinstates an account (UC-21). A suspended person cannot sign in, every session they have is ended at once,
/// and a verified provider disappears from search until reinstated. Admin accounts cannot be suspended here, nor can admins
/// suspend themselves.
/// </summary>
public sealed class SetUserStatusHandler(
    ICurrentUser current,
    IUserRepository users,
    IProviderApplicationRepository providers,
    IRefreshTokenRepository tokens,
    IAdminQueries queries,
    IAuditLog audit,
    IUnitOfWork unitOfWork,
    IClock clock,
    IAccountStatusCache? statusCache = null)
{
    public async Task<Result<AdminUserRow>> HandleAsync(Guid userId, bool suspend, CancellationToken cancellationToken)
    {
        if (!AdminGuard.IsAdmin(current))
        {
            return AdminGuard.Denied<AdminUserRow>();
        }

        if (userId == current.UserId)
        {
            return Result.Fail<AdminUserRow>(ErrorKind.Conflict, "user.self", "You cannot suspend your own account.");
        }

        var user = await users.FindByIdAsync(userId, cancellationToken);
        if (user is null || user.Status == UserStatus.Deleted)
        {
            return Result.Fail<AdminUserRow>(ErrorKind.NotFound, "user.not_found", "That account does not exist.");
        }

        if (user.HasRole(UserRole.Admin))
        {
            return Result.Fail<AdminUserRow>(ErrorKind.Conflict, "user.admin_protected", "Admin accounts cannot be suspended here.");
        }

        var now = clock.UtcNow;
        var provider = await providers.FindAsync(userId, cancellationToken);
        if (suspend && user.Status == UserStatus.Active)
        {
            user.Suspend(now);
            await tokens.RevokeAllForUserAsync(userId, now, cancellationToken);
            if (provider?.Status == ProviderStatus.Verified)
            {
                provider.Suspend(now);
            }

            await audit.RecordAsync(current.UserId, "user.suspended", "user", userId, cancellationToken);
        }
        else if (!suspend && user.Status == UserStatus.Suspended)
        {
            user.Reinstate(now);
            if (provider?.Status == ProviderStatus.Suspended)
            {
                provider.Reinstate(now);
            }

            await audit.RecordAsync(current.UserId, "user.reinstated", "user", userId, cancellationToken);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        statusCache?.Forget(userId);
        var row = await queries.UserAsync(userId, cancellationToken);
        return Result.Ok(row!);
    }
}
