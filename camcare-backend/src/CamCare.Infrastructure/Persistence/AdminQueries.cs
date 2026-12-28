using CamCare.Domain.Bookings;
using Microsoft.EntityFrameworkCore;
using CamCare.Application.Features.Admin;
using CamCare.Domain;
using CamCare.Domain.Auth;

namespace CamCare.Infrastructure.Persistence;

/// <summary>The admin console's read queries, each one SQL statement (two with the count).</summary>
internal sealed class AdminQueries(AppDbContext db) : IAdminQueries
{
    public async Task<(IReadOnlyList<AdminBookingRow> Items, int Total)> BookingsAsync(AdminBookingQuery query, CancellationToken cancellationToken)
    {
        var bookings = db.Bookings.AsNoTracking();
        if (query.Status is { } status)
        {
            bookings = bookings.Where(b => b.Status == status);
        }

        if (query.Search is { } search)
        {
            var (like, phone) = Patterns(search);
            var (customers, providers) = await PeopleAsync(like, phone, cancellationToken);
            bookings = bookings.Where(b => EF.Functions.ILike(b.Code, like)
                || customers.Contains(b.CustomerId) || providers.Contains(b.ProviderId));
        }

        var total = await bookings.CountAsync(cancellationToken);
        var items = await bookings
            .OrderByDescending(b => b.CreatedAt)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(b => new AdminBookingRow(
                b.Id,
                b.Code,
                b.Status,
                b.BookingType,
                db.Services.Where(s => s.Id == b.ServiceId).Select(s => s.TitleEn).FirstOrDefault() ?? "Service",
                b.CustomerId,
                db.Users.Where(u => u.Id == b.CustomerId).Select(u => u.DisplayName).FirstOrDefault() ?? "Customer",
                b.ProviderId,
                db.ProviderApplications.Where(p => p.Id == b.ProviderId).Select(p => p.BusinessName).FirstOrDefault() ?? "Provider",
                b.ScheduledStart,
                b.Total,
                b.Currency,
                b.CreatedAt))
            .ToListAsync(cancellationToken);
        return (items, total);
    }

    public async Task<(IReadOnlyList<AdminPaymentRow> Items, int Total)> PaymentsAsync(AdminPaymentQuery query, CancellationToken cancellationToken)
    {
        var payments = db.Payments.AsNoTracking().Join(db.Bookings.AsNoTracking(), p => p.BookingId, b => b.Id, (p, b) => new { p, b });
        if (query.Status is { } status)
        {
            payments = payments.Where(x => x.p.Status == status);
        }

        if (query.Search is { } search)
        {
            var (like, phone) = Patterns(search);
            var (customers, providers) = await PeopleAsync(like, phone, cancellationToken);
            payments = payments.Where(x => EF.Functions.ILike(x.b.Code, like)
                || (x.p.GatewayRef != null && EF.Functions.ILike(x.p.GatewayRef, like))
                || customers.Contains(x.b.CustomerId) || providers.Contains(x.b.ProviderId));
        }

        var total = await payments.CountAsync(cancellationToken);
        var items = await payments
            .OrderByDescending(x => x.p.CreatedAt)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(x => new AdminPaymentRow(
                x.p.Id,
                x.b.Id,
                x.b.Code,
                x.p.Method,
                x.p.Status,
                x.p.Amount,
                x.p.Currency,
                // The booking's commission includes its extra work, which was paid on its own.
                x.p.ExtraWorkId != null
                    ? db.ExtraWorks.Where(e => e.Id == x.p.ExtraWorkId).Select(e => e.CommissionAmount).FirstOrDefault()
                    : x.b.CommissionAmount - (db.ExtraWorks.Where(e => e.BookingId == x.b.Id).Sum(e => e.CommissionAmount) ?? 0m),
                x.p.GatewayRef,
                db.Users.Where(u => u.Id == x.b.CustomerId).Select(u => u.DisplayName).FirstOrDefault() ?? "Customer",
                db.ProviderApplications.Where(pa => pa.Id == x.b.ProviderId).Select(pa => pa.BusinessName).FirstOrDefault() ?? "Provider",
                x.p.CreatedAt,
                x.p.PaidAt))
            .ToListAsync(cancellationToken);
        return (items, total);
    }

    public async Task<(IReadOnlyList<AdminUserRow> Items, int Total)> UsersAsync(AdminUserQuery query, CancellationToken cancellationToken)
    {
        var users = db.Users.AsNoTracking().Where(u => u.Status != UserStatus.Deleted);
        if (query.Status is { } status)
        {
            users = users.Where(u => u.Status == status);
        }

        if (query.Role is { } role)
        {
            users = users.Where(u => u.RoleLinks.Any(r => r.Role == role));
        }

        if (query.Search is { } search)
        {
            var (like, phone) = Patterns(search);
            users = users.Where(u => EF.Functions.ILike(u.DisplayName, like)
                || (u.Phone != null && EF.Functions.ILike(u.Phone, phone))
                || (u.Email != null && EF.Functions.ILike(u.Email, like))
                || db.ProviderApplications.Any(p => p.Id == u.Id && EF.Functions.ILike(p.BusinessName, like)));
        }

        var total = await users.CountAsync(cancellationToken);
        var rows = await users
            .OrderByDescending(u => u.CreatedAt)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(Row)
            .ToListAsync(cancellationToken);
        await AddProvidersAsync(rows, cancellationToken);
        return (rows.Select(r => r.ToRow()).ToList(), total);
    }

    public async Task<AdminUserRow?> UserAsync(Guid userId, CancellationToken cancellationToken)
    {
        var row = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(Row).FirstOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            return null;
        }

        await AddProvidersAsync([row], cancellationToken);
        return row.ToRow();
    }

    /// <summary>Provider accounts share the user's id: one query adds their business name and status.</summary>
    private async Task AddProvidersAsync(List<UserRowData> rows, CancellationToken cancellationToken)
    {
        var ids = rows.Select(r => r.Id).ToList();
        var providers = await db.ProviderApplications.AsNoTracking()
            .Where(p => ids.Contains(p.Id))
            .Select(p => new { p.Id, p.Status, p.BusinessName })
            .ToListAsync(cancellationToken);
        foreach (var row in rows)
        {
            var provider = providers.FirstOrDefault(p => p.Id == row.Id);
            row.ProviderStatus = provider?.Status;
            row.BusinessName = provider?.BusinessName;
        }
    }

    public async Task<IReadOnlyDictionary<BookingStatus, int>> BookingCountsAsync(CancellationToken cancellationToken) =>
        await db.Bookings.AsNoTracking()
            .GroupBy(b => b.Status)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, cancellationToken);

    public async Task<IReadOnlyList<BookingFact>> BookingsCreatedSinceAsync(DateTimeOffset since, CancellationToken cancellationToken) =>
        (await db.Bookings.AsNoTracking()
            .Where(b => b.CreatedAt >= since)
            .Select(b => new { b.Status, b.CreatedAt, b.StatusChangedAt, b.ScheduledStart, b.BookingType })
            .ToListAsync(cancellationToken))
        .Select(b => new BookingFact(b.Status, b.CreatedAt)
        {
            RespondBy = b.Status != BookingStatus.Requested ? null
                : ResponseDeadline.For(b.StatusChangedAt, b.ScheduledStart, b.BookingType == BookingType.QuoteBased ? ResponseDeadline.QuoteWindow : ResponseDeadline.Window),
        })
        .ToList();

    public async Task<IReadOnlyList<PaymentFact>> PaymentsPaidSinceAsync(DateTimeOffset since, CancellationToken cancellationToken)
    {
        var rows = await db.Payments.AsNoTracking()
            .Where(p => p.Status == PaymentStatus.Succeeded && p.PaidAt != null && p.PaidAt >= since)
            .Join(db.Bookings.AsNoTracking(), p => p.BookingId, b => b.Id, (p, b) => new
            {
                p.Amount,
                p.Currency,
                CommissionAmount = p.ExtraWorkId != null
                    ? db.ExtraWorks.Where(e => e.Id == p.ExtraWorkId).Select(e => e.CommissionAmount).FirstOrDefault()
                    : b.CommissionAmount - (db.ExtraWorks.Where(e => e.BookingId == b.Id).Sum(e => e.CommissionAmount) ?? 0m),
                p.PaidAt,
            })
            .ToListAsync(cancellationToken);
        return rows.Select(r => new PaymentFact(r.Amount, r.Currency.Trim(), r.CommissionAmount ?? 0m, r.PaidAt!.Value)).ToList();
    }

    public async Task<UserCounts> UserCountsAsync(DateTimeOffset newSince, CancellationToken cancellationToken)
    {
        var customers = await db.Users.AsNoTracking().CountAsync(u => u.Status != UserStatus.Deleted && u.RoleLinks.Any(r => r.Role == UserRole.Customer), cancellationToken);
        var providers = await db.ProviderApplications.AsNoTracking().CountAsync(p => p.Status == ProviderStatus.Verified, cancellationToken);
        var fresh = await db.Users.AsNoTracking().CountAsync(u => u.Status != UserStatus.Deleted && u.CreatedAt >= newSince, cancellationToken);
        return new UserCounts(customers, providers, fresh);
    }

    private static readonly System.Linq.Expressions.Expression<Func<User, UserRowData>> Row = u => new UserRowData
    {
        Id = u.Id,
        DisplayName = u.DisplayName,
        Phone = u.Phone,
        Email = u.Email,
        Roles = u.RoleLinks.Select(r => r.Role).ToList(),
        Status = u.Status,
        CreatedAt = u.CreatedAt,
    };

    /// <summary>"%search%" with the search's own % and _ taken literally.</summary>
    internal static string Like(string search) => Patterns(search).Like;

    /// <summary>Whose bookings a search means. Looked up first: there are far fewer people than bookings to compare the text with.</summary>
    private async Task<(Guid[] Customers, Guid[] Providers)> PeopleAsync(string like, string phone, CancellationToken cancellationToken) =>
        (await db.Users.Where(u => EF.Functions.ILike(u.DisplayName, like) || (u.Phone != null && EF.Functions.ILike(u.Phone, phone))).Select(u => u.Id).ToArrayAsync(cancellationToken),
            await db.ProviderApplications.Where(p => EF.Functions.ILike(p.BusinessName, like)).Select(p => p.Id).ToArrayAsync(cancellationToken));

    /// <summary>"%search%" for names and codes; a local number like 012 345 678 also matches its stored +85512345678.</summary>
    private static (string Like, string Phone) Patterns(string search)
    {
        var escaped = search.Replace(@"\", @"\\", StringComparison.Ordinal).Replace("%", @"\%", StringComparison.Ordinal).Replace("_", @"\_", StringComparison.Ordinal);
        var digits = new string(search.Where(char.IsDigit).ToArray());
        var phone = digits.Length >= 6 && digits.StartsWith('0') ? "+855" + digits[1..] : digits.Length >= 6 ? digits : escaped;
        return ($"%{escaped}%", $"%{phone}%");
    }

    private sealed class UserRowData
    {
        public Guid Id { get; init; }
        public string DisplayName { get; init; } = "";
        public string? Phone { get; init; }
        public string? Email { get; init; }
        public List<UserRole> Roles { get; init; } = [];
        public UserStatus Status { get; init; }
        public DateTimeOffset CreatedAt { get; init; }
        public ProviderStatus? ProviderStatus { get; set; }
        public string? BusinessName { get; set; }

        public AdminUserRow ToRow() => new(Id, DisplayName, Phone, Email, Roles, Status, ProviderStatus, BusinessName, CreatedAt);
    }
}
