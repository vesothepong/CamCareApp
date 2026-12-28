using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using CamCare.Application.Abstractions;
using CamCare.Application.Common;
using CamCare.Application.Features.Bookings;
using CamCare.Domain;
using CamCare.Domain.Bookings;
using CamCare.Domain.Catalog;
using CamCare.Domain.Common;
using CamCare.Domain.Quotations;
using CamCare.Domain.Scheduling;

namespace CamCare.Infrastructure.Persistence;

internal sealed class CatalogReadStore(AppDbContext db) : ICatalogReadStore
{
    public async Task<IReadOnlyList<CategoryRecord>> ListActiveCategoriesAsync(CancellationToken cancellationToken) =>
        await db.Categories.AsNoTracking()
            .Where(c => c.IsActive)
            .OrderBy(c => c.SortOrder)
            .Select(c => new CategoryRecord(c.Id, c.NameEn, c.NameKm, c.DefaultBookingType, c.SortOrder))
            .ToListAsync(cancellationToken);
}

internal sealed class ProviderDirectory(AppDbContext db) : IProviderDirectory
{
    public async Task<ProviderStatus?> GetStatusAsync(Guid providerId, CancellationToken cancellationToken) =>
        await db.ProviderApplications.AsNoTracking()
            .Where(p => p.Id == providerId)
            .Select(p => (ProviderStatus?)p.Status)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<bool> IsListedAsync(Guid providerId, CancellationToken cancellationToken) =>
        db.ProviderApplications.AsNoTracking().AnyAsync(p => p.Id == providerId && p.Status == ProviderStatus.Verified && p.PausedAt == null, cancellationToken);

    public Task<bool> BooksInstantlyAsync(Guid providerId, CancellationToken cancellationToken) =>
        db.ProviderApplications.AsNoTracking().AnyAsync(p => p.Id == providerId && p.InstantBooking, cancellationToken);
}

internal sealed class CatalogRepository(AppDbContext db) : ICatalogRepository
{
    public Task<Category?> FindCategoryAsync(Guid id, CancellationToken cancellationToken) =>
        db.Categories.Include(c => c.DocumentRules).FirstOrDefaultAsync(c => c.Id == id, cancellationToken);

    public Task<bool> CategoryNameExistsAsync(string nameEn, Guid? exceptId, CancellationToken cancellationToken)
    {
        // Same name ignoring case, done by PostgreSQL (ILIKE with the wildcards escaped, so it is an exact match).
        var exact = nameEn.Replace(@"\", @"\\", StringComparison.Ordinal).Replace("%", @"\%", StringComparison.Ordinal).Replace("_", @"\_", StringComparison.Ordinal);
        return db.Categories.AnyAsync(c => c.Id != exceptId && EF.Functions.ILike(c.NameEn, exact), cancellationToken);
    }

    public async Task AddCategoryAsync(Category category, CancellationToken cancellationToken) => await db.Categories.AddAsync(category, cancellationToken);

    public async Task<IReadOnlyList<Category>> ListCategoriesAsync(bool includeRetired, CancellationToken cancellationToken) =>
        await db.Categories.AsNoTracking().Include(c => c.DocumentRules)
            .Where(c => includeRetired || c.IsActive)
            .ToListAsync(cancellationToken);

    public Task<ProviderService?> FindServiceAsync(Guid id, CancellationToken cancellationToken) =>
        db.Services.FirstOrDefaultAsync(s => s.Id == id, cancellationToken);

    public async Task AddServiceAsync(ProviderService service, CancellationToken cancellationToken) => await db.Services.AddAsync(service, cancellationToken);

    public async Task<IReadOnlyList<ProviderService>> ListServicesAsync(Guid providerId, bool activeOnly, CancellationToken cancellationToken) =>
        await db.Services.AsNoTracking()
            .Where(s => s.ProviderId == providerId && (!activeOnly || s.IsActive))
            .OrderBy(s => s.TitleEn)
            .ToListAsync(cancellationToken);

    public Task<bool> IsApprovedForCategoryAsync(Guid providerId, Guid categoryId, CancellationToken cancellationToken) =>
        db.ProviderCategories.AnyAsync(l => l.ProviderId == providerId && l.CategoryId == categoryId && l.Status == DocStatus.Approved, cancellationToken);
}

internal sealed class ScheduleRepository(AppDbContext db) : IScheduleRepository
{
    public async Task<IReadOnlyList<WorkingHours>> ListHoursAsync(Guid providerId, CancellationToken cancellationToken) =>
        await db.WorkingHours.Where(h => h.ProviderId == providerId).ToListAsync(cancellationToken);

    public async Task ReplaceHoursAsync(Guid providerId, IReadOnlyList<WorkingHours> hours, CancellationToken cancellationToken)
    {
        // Removed and added in the same save, so the week changes all at once or not at all.
        db.WorkingHours.RemoveRange(await db.WorkingHours.Where(h => h.ProviderId == providerId).ToListAsync(cancellationToken));
        await db.WorkingHours.AddRangeAsync(hours, cancellationToken);
    }

    public async Task<IReadOnlyList<TimeOff>> ListTimeOffAsync(Guid providerId, DateTimeOffset rangeStart, DateTimeOffset rangeEnd, CancellationToken cancellationToken)
    {
        // Npgsql writes timestamptz parameters only with a zero offset.
        var start = rangeStart.ToUniversalTime();
        var end = rangeEnd.ToUniversalTime();
        return await db.TimeOff.AsNoTracking()
            .Where(t => t.ProviderId == providerId && t.StartsAt < end && t.EndsAt > start)
            .ToListAsync(cancellationToken);
    }

    public Task<TimeOff?> FindTimeOffAsync(Guid id, CancellationToken cancellationToken) => db.TimeOff.FirstOrDefaultAsync(t => t.Id == id, cancellationToken);

    public async Task AddTimeOffAsync(TimeOff timeOff, CancellationToken cancellationToken) => await db.TimeOff.AddAsync(timeOff, cancellationToken);

    public void RemoveTimeOff(TimeOff timeOff) => db.TimeOff.Remove(timeOff);

    public async Task<IReadOnlyList<ServiceArea>> ListAreasAsync(Guid providerId, CancellationToken cancellationToken) =>
        await db.ServiceAreas.Where(a => a.ProviderId == providerId).ToListAsync(cancellationToken);

    public Task<WorkArea?> FindWorkAreaAsync(Guid providerId, CancellationToken cancellationToken) =>
        db.WorkAreas.FirstOrDefaultAsync(a => a.ProviderId == providerId, cancellationToken);

    public async Task AddWorkAreaAsync(WorkArea area, CancellationToken cancellationToken) => await db.WorkAreas.AddAsync(area, cancellationToken);

    public async Task ReplaceAreasAsync(Guid providerId, IReadOnlyList<ServiceArea> areas, CancellationToken cancellationToken)
    {
        // Keep districts that stay, so their rows are untouched; remove the dropped ones and add the new ones.
        var existing = await db.ServiceAreas.Where(a => a.ProviderId == providerId).ToListAsync(cancellationToken);
        var wanted = areas.ToDictionary(a => a.District.ToUpperInvariant());
        db.ServiceAreas.RemoveRange(existing.Where(e => !wanted.ContainsKey(e.District.ToUpperInvariant())));
        var kept = existing.Select(e => e.District.ToUpperInvariant()).ToHashSet();
        await db.ServiceAreas.AddRangeAsync(areas.Where(a => !kept.Contains(a.District.ToUpperInvariant())), cancellationToken);
    }
}

internal sealed class BookingLabelSource(AppDbContext db) : IBookingLabelSource
{
    public async Task<IReadOnlyDictionary<Guid, BookingLabel>> GetAsync(IReadOnlyCollection<Guid> bookingIds, Guid viewerId, string language, CancellationToken cancellationToken)
    {
        var rows = await db.Bookings.AsNoTracking()
            .Where(b => bookingIds.Contains(b.Id) && (b.CustomerId == viewerId || b.ProviderId == viewerId))
            .Select(b => new
            {
                b.Id,
                IsCustomer = b.CustomerId == viewerId,
                TitleEn = db.Services.Where(s => s.Id == b.ServiceId).Select(s => s.TitleEn).FirstOrDefault(),
                TitleKm = db.Services.Where(s => s.Id == b.ServiceId).Select(s => s.TitleKm).FirstOrDefault(),
                Business = db.ProviderApplications.Where(p => p.Id == b.ProviderId).Select(p => p.BusinessName).FirstOrDefault(),
                Customer = db.Users.Where(u => u.Id == b.CustomerId).Select(u => u.DisplayName).FirstOrDefault(),
                Quote = db.Quotations.Where(q => q.BookingId == b.Id).Select(q => (QuotationStatus?)q.Status).FirstOrDefault(),
                Others = b.Status == BookingStatus.Requested && b.BookingType == BookingType.FixedPrice && b.ProviderId == viewerId
                    ? db.Bookings.Count(o => o.ProviderId == b.ProviderId && o.CustomerId != b.CustomerId && o.Status == BookingStatus.Requested && o.BookingType == BookingType.FixedPrice
                        && o.ScheduledStart < b.ScheduledEnd && o.ScheduledEnd > b.ScheduledStart)
                    : 0,
                Held = b.Status == BookingStatus.Requested && b.BookingType == BookingType.FixedPrice
                    && db.Bookings.Any(o => o.ProviderId == b.ProviderId && o.Id != b.Id && o.Status == BookingStatus.PaymentPending
                        && o.ScheduledStart < b.ScheduledEnd && o.ScheduledEnd > b.ScheduledStart),
                Asked = b.RequestGroupId == null ? 1 : db.Bookings.Count(o => o.RequestGroupId == b.RequestGroupId),
            })
            .ToListAsync(cancellationToken);

        return rows.ToDictionary(
            r => r.Id,
            r => new BookingLabel(
                (language == "km" && !string.IsNullOrWhiteSpace(r.TitleKm) ? r.TitleKm : r.TitleEn) ?? "Service",
                (r.IsCustomer ? r.Business : r.Customer) ?? "CamCare user",
                r.Quote)
            {
                OthersWaiting = r.Others,
                TimeHeld = r.Held,
                AskedProviders = r.Asked,
            });
    }
}

internal sealed class BookingRepository(AppDbContext db) : IBookingRepository
{
    /// <summary>Nothing more happens with these (the apps call them past bookings).</summary>
    private static readonly BookingStatus[] Over =
        [BookingStatus.Completed, BookingStatus.Declined, BookingStatus.Expired, BookingStatus.Rejected, BookingStatus.Cancelled, BookingStatus.Refunded];

    public async Task AddAsync(Booking booking, CancellationToken cancellationToken) => await db.Bookings.AddAsync(booking, cancellationToken);

    public Task<Booking?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        db.Bookings.FirstOrDefaultAsync(b => b.Id == id, cancellationToken);

    public async Task<IReadOnlyList<Booking>> FindManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        await db.Bookings.AsNoTracking().Where(b => ids.Contains(b.Id)).ToListAsync(cancellationToken);

    public async Task<(IReadOnlyList<Booking> Items, int Total)> ListAsync(BookingListQuery query, CancellationToken cancellationToken)
    {
        var mine = db.Bookings.AsNoTracking()
            .Where(b => query.AsProvider ? b.ProviderId == query.UserId : b.CustomerId == query.UserId);
        if (query.Status is { } status)
        {
            mine = mine.Where(b => b.Status == status);
        }

        if (query.Active is { } active)
        {
            mine = query.AsProvider
                ? mine.Where(b => Over.Contains(b.Status) != active)
                : mine.Where(b => (!Over.Contains(b.Status) || (b.RequestGroupId != null && db.Bookings.Any(o => o.RequestGroupId == b.RequestGroupId && !Over.Contains(o.Status)))) == active);
        }

        var total = await mine.CountAsync(cancellationToken);
        var items = await mine.OrderByDescending(b => b.CreatedAt).ThenByDescending(b => b.Id)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToListAsync(cancellationToken);
        return (items, total);
    }

    public async Task<IReadOnlyList<TimeRange>> ListHoldingRangesAsync(Guid providerId, DateTimeOffset rangeStart, DateTimeOffset rangeEnd, CancellationToken cancellationToken)
    {
        // The same four statuses as BookingStateMachine.HoldsSlot and the exclusion constraint in the database.
        rangeStart = rangeStart.ToUniversalTime();
        rangeEnd = rangeEnd.ToUniversalTime();
        var rows = await db.Bookings.AsNoTracking()
            .Where(b => b.ProviderId == providerId
                && (b.Status == BookingStatus.PaymentPending || b.Status == BookingStatus.Paid || b.Status == BookingStatus.InProgress || b.Status == BookingStatus.AwaitingConfirmation)
                && b.ScheduledStart < rangeEnd && b.ScheduledEnd > rangeStart)
            .Select(b => new { Start = b.ScheduledStart!.Value, End = b.ScheduledEnd!.Value })
            .ToListAsync(cancellationToken);
        return rows.Select(r => new TimeRange(r.Start, r.End)).ToList();
    }

    public async Task<IReadOnlyList<Booking>> ListDueForTimeoutAsync(DateTimeOffset now, TimeSpan remindBefore, int limit, CancellationToken cancellationToken)
    {
        now = now.ToUniversalTime();
        var soon = now + remindBefore;
        var minimum = now - ResponseDeadline.Minimum;
        var fixedSent = ResponseDeadline.SentBefore(soon, ResponseDeadline.Window);
        var quoteSent = ResponseDeadline.SentBefore(soon, ResponseDeadline.QuoteWindow);
        var jobSoon = soon + ResponseDeadline.BeforeJob;
        var due = await db.Bookings
            .Where(b => b.Status == BookingStatus.Requested && b.StatusChangedAt <= minimum
                && (b.StatusChangedAt <= (b.BookingType == BookingType.QuoteBased ? quoteSent : fixedSent) || b.ScheduledStart <= jobSoon))
            .OrderBy(b => b.StatusChangedAt).Take(limit).ToListAsync(cancellationToken);

        var holdCutoff = now - Booking.PaymentHold;
        due.AddRange(await db.Bookings.Where(b => b.Status == BookingStatus.PaymentPending && b.StatusChangedAt <= holdCutoff)
            .OrderBy(b => b.StatusChangedAt).Take(limit).ToListAsync(cancellationToken));

        var confirmCutoff = now - Booking.ConfirmationWindow;
        due.AddRange(await db.Bookings.Where(b => b.Status == BookingStatus.AwaitingConfirmation && b.StatusChangedAt <= confirmCutoff)
            .OrderBy(b => b.StatusChangedAt).Take(limit).ToListAsync(cancellationToken));
        return due;
    }

    public async Task<IReadOnlyList<Booking>> ListLateJobsAsync(DateTimeOffset? after, DateTimeOffset until, int limit, CancellationToken cancellationToken)
    {
        // The same moment as Booking.LateSince: the start of a job not started, the end of one that is.
        var to = until.ToUniversalTime();
        var from = (after ?? DateTimeOffset.UnixEpoch).ToUniversalTime();
        return await db.Bookings
            .Where(b => b.DoneAskedAt == null
                && ((b.Status == BookingStatus.Paid && (b.ScheduledStart ?? b.StatusChangedAt) <= to && (b.ScheduledStart ?? b.StatusChangedAt) > from)
                    || (b.Status == BookingStatus.InProgress && (b.ScheduledEnd ?? b.StatusChangedAt) <= to && b.StatusChangedAt <= to
                        && ((b.ScheduledEnd ?? b.StatusChangedAt) > from || b.StatusChangedAt > from))))
            .OrderBy(b => b.ScheduledStart)
            .Take(limit)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Booking>> ListPaidJobsAsync(DateTimeOffset after, DateTimeOffset until, int limit, CancellationToken cancellationToken)
    {
        var (start, end) = (after.ToUniversalTime(), until.ToUniversalTime());
        return await db.Bookings.AsNoTracking().Where(b => b.Status == BookingStatus.Paid && b.ScheduledStart > start && b.ScheduledStart <= end)
            .OrderBy(b => b.ScheduledStart).Take(limit).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Guid>> ListUnansweredJobsAsync(DateTimeOffset askedBefore, int limit, CancellationToken cancellationToken)
    {
        var before = askedBefore.ToUniversalTime();
        return await db.Bookings
            .Where(b => (b.Status == BookingStatus.Paid || b.Status == BookingStatus.InProgress) && b.DoneAskedAt <= before)
            .OrderBy(b => b.DoneAskedAt).Select(b => b.Id).Take(limit).ToListAsync(cancellationToken);
    }

    public Task LockRequestsOfAsync(Guid customerId, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"booking-requests:" + customerId.ToString("N")}, 0))", cancellationToken);

    public async Task<IReadOnlyList<Booking>> ListOpenOfCustomerAsync(Guid customerId, CancellationToken cancellationToken) =>
        await db.Bookings.AsNoTracking()
            .Where(b => b.CustomerId == customerId
                && (b.Status == BookingStatus.Requested || b.Status == BookingStatus.Accepted || b.Status == BookingStatus.InspectionScheduled
                    || b.Status == BookingStatus.Quoted || b.Status == BookingStatus.PaymentPending || b.Status == BookingStatus.Paid
                    || b.Status == BookingStatus.InProgress || b.Status == BookingStatus.AwaitingConfirmation))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Booking>> ListRequestsForTakenTimesAsync(int limit, CancellationToken cancellationToken) =>
        await db.Bookings
            .Where(b => (b.Status == BookingStatus.Requested || b.Status == BookingStatus.Quoted)
                && db.Bookings.Any(p => p.ProviderId == b.ProviderId
                    && (p.Status == BookingStatus.Paid || p.Status == BookingStatus.InProgress || p.Status == BookingStatus.AwaitingConfirmation)
                    // A request is for the time the customer asked for; a price is for the time the provider put in it.
                    && ((b.Status == BookingStatus.Requested && p.ScheduledStart < b.ScheduledEnd && p.ScheduledEnd > b.ScheduledStart)
                        || (b.Status == BookingStatus.Quoted && db.Quotations.Any(q => q.BookingId == b.Id && q.Versions.Any(v =>
                            v.Status == QuotationStatus.Pending && p.ScheduledStart < v.ProposedEnd && p.ScheduledEnd > v.ProposedStart))))))
            .OrderBy(b => b.CreatedAt)
            .Take(limit)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Booking>> ListGroupAsync(Guid groupId, CancellationToken cancellationToken) =>
        await db.Bookings.AsNoTracking().Where(b => b.RequestGroupId == groupId).OrderBy(b => b.CreatedAt).ThenBy(b => b.Id).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Booking>> ListOpenBesideChosenAsync(int limit, CancellationToken cancellationToken) =>
        await db.Bookings
            .Where(b => b.RequestGroupId != null
                && (b.Status == BookingStatus.Requested || b.Status == BookingStatus.Accepted || b.Status == BookingStatus.InspectionScheduled
                    || b.Status == BookingStatus.Quoted || b.Status == BookingStatus.PaymentPending)
                && db.Bookings.Any(p => p.RequestGroupId == b.RequestGroupId
                    && (p.Status == BookingStatus.Paid || p.Status == BookingStatus.InProgress || p.Status == BookingStatus.AwaitingConfirmation || p.Status == BookingStatus.Completed)))
            .OrderBy(b => b.CreatedAt)
            .Take(limit)
            .ToListAsync(cancellationToken);
}

internal sealed class QuotationRepository(AppDbContext db) : IQuotationRepository
{
    public Task<Quotation?> FindByBookingAsync(Guid bookingId, CancellationToken cancellationToken) =>
        db.Quotations
            .Include(q => q.Versions).ThenInclude(v => v.Lines)
            .AsSplitQuery()
            .FirstOrDefaultAsync(q => q.BookingId == bookingId, cancellationToken);

    public async Task AddAsync(Quotation quotation, CancellationToken cancellationToken) => await db.Quotations.AddAsync(quotation, cancellationToken);

    public async Task<IReadOnlyList<QuotationVersion>> FindVersionsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        await db.Set<QuotationVersion>().AsNoTracking().Include(v => v.Lines).Where(v => ids.Contains(v.Id)).ToListAsync(cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, Guid>> FindVersionBookingsAsync(IReadOnlyCollection<Guid> versionIds, CancellationToken cancellationToken) =>
        await db.Quotations.AsNoTracking()
            .SelectMany(q => q.Versions, (q, v) => new { v.Id, q.BookingId })
            .Where(x => versionIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.BookingId, cancellationToken);
}

/// <summary>Finds the commission in force: the newest rule that has started, for the provider, then the category, then everyone.</summary>
internal sealed class CommissionRates(AppDbContext db) : ICommissionRates
{
    public async Task<decimal> GetRateAsync(Guid providerId, Guid categoryId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        now = now.ToUniversalTime();
        var row = await db.Database.SqlQuery<CommissionRow>($"""
            SELECT
              (SELECT rate_percent FROM commission_rules
                WHERE scope = 'provider' AND scope_id = {providerId} AND effective_from <= {now}
                ORDER BY effective_from DESC LIMIT 1) AS "ProviderRate",
              COALESCE(
                (SELECT rate_percent FROM commission_rules
                  WHERE scope = 'category' AND scope_id = {categoryId} AND effective_from <= {now}
                  ORDER BY effective_from DESC LIMIT 1),
                (SELECT commission_override FROM categories WHERE id = {categoryId})) AS "CategoryRate",
              (SELECT rate_percent FROM commission_rules
                WHERE scope = 'global' AND effective_from <= {now}
                ORDER BY effective_from DESC LIMIT 1) AS "GlobalRate"
            """).SingleAsync(cancellationToken);

        return CommissionPolicy.Resolve(row.ProviderRate, row.CategoryRate, row.GlobalRate);
    }
}

/// <summary>Calls the search_providers function (migrations 003 and 013). The parameters are cast so PostgreSQL knows their types when null.</summary>
internal sealed class ProviderSearch(AppDbContext db) : IProviderSearch
{
    public async Task<ProviderSearchPage> SearchAsync(ProviderSearchQuery query, CancellationToken cancellationToken)
    {
        var sort = query.Sort switch
        {
            ProviderSort.Price => "price",
            ProviderSort.Response => "response",
            ProviderSort.Distance => "distance",
            _ => "rating",
        };
        var offset = (query.Page - 1) * query.PageSize;

        var rows = await db.Database.SqlQuery<SearchRow>($"""
            SELECT provider_id AS "ProviderId", business_name AS "BusinessName", rating_avg AS "RatingAvg", rating_count AS "RatingCount",
                   from_price AS "FromPrice", currency::text AS "Currency", service_count::int AS "ServiceCount",
                   avg_response_minutes AS "AvgResponseMinutes", total_count AS "TotalCount",
                   distance AS "Distance", serves AS "Serves"
            FROM search_providers({query.CategoryId}::uuid, {query.District}::text, {query.MinRating}::numeric, {query.MaxPrice}::numeric,
                                  {sort}::text, {query.PageSize}::int, {offset}::int,
                                  {query.Near?.Latitude}::numeric, {query.Near?.Longitude}::numeric, {query.Anywhere}::boolean)
            """).ToListAsync(cancellationToken);

        var total = rows.Count > 0 ? rows[0].TotalCount : 0;
        var items = rows.Select(r => new ProviderSearchItem(r.ProviderId, r.BusinessName, r.RatingAvg, r.RatingCount, r.FromPrice, r.Currency, r.ServiceCount, r.AvgResponseMinutes)
        {
            DistanceKm = r.Distance is { } km ? Coverage.RoundedKm(km) : null,
            Serves = r.Serves,
        }).ToList();
        return new ProviderSearchPage(items, total, query.Page, query.PageSize);
    }

}

/// <summary>Saves the changes of one request as a single transaction and translates database rule violations.</summary>
internal sealed class UnitOfWork(AppDbContext db) : IUnitOfWork, IAsyncDisposable, IDisposable
{
    private IDbContextTransaction? _open;

    public async Task CheckpointAsync(CancellationToken cancellationToken)
    {
        _open ??= await db.Database.BeginTransactionAsync(cancellationToken);
        await SaveAsync(cancellationToken);
    }

    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        await SaveAsync(cancellationToken);
        if (_open is not null)
        {
            await _open.CommitAsync(cancellationToken);
            await _open.DisposeAsync();
            _open = null;
        }
    }

    // A transaction that was never completed (the request failed half way) is rolled back here.
    public async ValueTask DisposeAsync()
    {
        if (_open is not null)
        {
            await _open.DisposeAsync();
            _open = null;
        }
    }

    // Same rollback for a scope that is disposed synchronously.
    public void Dispose()
    {
        _open?.Dispose();
        _open = null;
    }

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Someone else changed the same row first, for example a provider accepting while the timeout job expires the request.
            throw new DataConflictException("data.concurrent_update", "The data was changed by someone else. Try again.");
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException postgres)
        {
            throw PostgresExceptionTranslator.Translate(postgres);
        }
    }
}

/// <summary>One row of the commission query. Column aliases match these property names.</summary>
internal sealed class CommissionRow
{
    public decimal? ProviderRate { get; set; }
    public decimal? CategoryRate { get; set; }
    public decimal? GlobalRate { get; set; }
}

/// <summary>One row of search_providers. Column aliases match these property names.</summary>
internal sealed class SearchRow
{
    public Guid ProviderId { get; set; }
    public string BusinessName { get; set; } = string.Empty;
    public decimal RatingAvg { get; set; }
    public int RatingCount { get; set; }
    public decimal? FromPrice { get; set; }
    public string? Currency { get; set; }
    public int ServiceCount { get; set; }
    public int? AvgResponseMinutes { get; set; }
    public long TotalCount { get; set; }
    public double? Distance { get; set; }
    public bool Serves { get; set; }
}
