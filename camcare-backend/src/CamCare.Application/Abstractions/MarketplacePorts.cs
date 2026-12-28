using CamCare.Domain;
using CamCare.Domain.Bookings;
using CamCare.Domain.Catalog;
using CamCare.Domain.Common;
using CamCare.Domain.Providers;
using CamCare.Domain.Quotations;
using CamCare.Domain.Scheduling;

namespace CamCare.Application.Abstractions;

public interface ICatalogRepository
{
    Task<Category?> FindCategoryAsync(Guid id, CancellationToken cancellationToken);

    Task<bool> CategoryNameExistsAsync(string nameEn, Guid? exceptId, CancellationToken cancellationToken);

    Task AddCategoryAsync(Category category, CancellationToken cancellationToken);

    Task<IReadOnlyList<Category>> ListCategoriesAsync(bool includeRetired, CancellationToken cancellationToken);

    Task<ProviderService?> FindServiceAsync(Guid id, CancellationToken cancellationToken);

    Task AddServiceAsync(ProviderService service, CancellationToken cancellationToken);

    Task<IReadOnlyList<ProviderService>> ListServicesAsync(Guid providerId, bool activeOnly, CancellationToken cancellationToken);

    /// <summary>True if an admin approved the provider for this category during verification.</summary>
    Task<bool> IsApprovedForCategoryAsync(Guid providerId, Guid categoryId, CancellationToken cancellationToken);
}

public interface IScheduleRepository
{
    Task<IReadOnlyList<WorkingHours>> ListHoursAsync(Guid providerId, CancellationToken cancellationToken);

    /// <summary>Replaces the whole weekly plan in one step.</summary>
    Task ReplaceHoursAsync(Guid providerId, IReadOnlyList<WorkingHours> hours, CancellationToken cancellationToken);

    Task<IReadOnlyList<TimeOff>> ListTimeOffAsync(Guid providerId, DateTimeOffset rangeStart, DateTimeOffset rangeEnd, CancellationToken cancellationToken);

    Task<TimeOff?> FindTimeOffAsync(Guid id, CancellationToken cancellationToken);

    Task AddTimeOffAsync(TimeOff timeOff, CancellationToken cancellationToken);

    void RemoveTimeOff(TimeOff timeOff);

    Task<IReadOnlyList<ServiceArea>> ListAreasAsync(Guid providerId, CancellationToken cancellationToken);

    /// <summary>The provider's base and distance; null until they set one.</summary>
    Task<WorkArea?> FindWorkAreaAsync(Guid providerId, CancellationToken cancellationToken);

    Task AddWorkAreaAsync(WorkArea area, CancellationToken cancellationToken);

    Task ReplaceAreasAsync(Guid providerId, IReadOnlyList<ServiceArea> areas, CancellationToken cancellationToken);
}

public sealed record BookingListQuery(Guid UserId, bool AsProvider, BookingStatus? Status, int Page, int PageSize)
{
    /// <summary>
    /// True for what is still going on, false for what is over, null for both. For the customer a price request that went to
    /// several providers is one thing: while one of its bookings goes on, all of them count as going on.
    /// </summary>
    public bool? Active { get; init; }
}

public interface IBookingRepository
{
    Task AddAsync(Booking booking, CancellationToken cancellationToken);

    Task<Booking?> FindAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Bookings by id, to read only: for the cards in the chat.</summary>
    Task<IReadOnlyList<Booking>> FindManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    Task<(IReadOnlyList<Booking> Items, int Total)> ListAsync(BookingListQuery query, CancellationToken cancellationToken);

    /// <summary>Time a provider is already committed to: bookings that hold a slot and overlap the range.</summary>
    Task<IReadOnlyList<TimeRange>> ListHoldingRangesAsync(Guid providerId, DateTimeOffset rangeStart, DateTimeOffset rangeEnd, CancellationToken cancellationToken);

    /// <summary>
    /// Bookings whose time limit has passed, up to <paramref name="limit"/> of each kind so that one kind never keeps another
    /// waiting: requests without an answer (also those with <paramref name="remindBefore"/> left, or less), unpaid holds, and
    /// jobs that wait for the customer to confirm.
    /// </summary>
    Task<IReadOnlyList<Booking>> ListDueForTimeoutAsync(DateTimeOffset now, TimeSpan remindBefore, int limit, CancellationToken cancellationToken);

    /// <summary>Paid jobs not done whose <see cref="Booking.LateSince"/> is in the range, and about which the customer was not asked, the oldest first.</summary>
    Task<IReadOnlyList<Booking>> ListLateJobsAsync(DateTimeOffset? after, DateTimeOffset until, int limit, CancellationToken cancellationToken);

    /// <summary>Paid jobs that start in the range, to read only.</summary>
    Task<IReadOnlyList<Booking>> ListPaidJobsAsync(DateTimeOffset after, DateTimeOffset until, int limit, CancellationToken cancellationToken);

    /// <summary>Jobs about which the customer was asked before <paramref name="askedBefore"/> and did not answer.</summary>
    Task<IReadOnlyList<Guid>> ListUnansweredJobsAsync(DateTimeOffset askedBefore, int limit, CancellationToken cancellationToken);

    /// <summary>
    /// Makes this customer's requests go one at a time until the open transaction ends, so two quick taps cannot both
    /// find that nothing is waiting yet.
    /// </summary>
    Task LockRequestsOfAsync(Guid customerId, CancellationToken cancellationToken);

    /// <summary>The customer's bookings that have not ended: from requested to waiting for confirmation.</summary>
    Task<IReadOnlyList<Booking>> ListOpenOfCustomerAsync(Guid customerId, CancellationToken cancellationToken);

    /// <summary>
    /// Requests that wait for a time their provider now has a paid job in, and prices sent for such a time. Neither can
    /// become a job any more.
    /// </summary>
    Task<IReadOnlyList<Booking>> ListRequestsForTakenTimesAsync(int limit, CancellationToken cancellationToken);

    /// <summary>The bookings of one price request that went to several providers, to read only, oldest first.</summary>
    Task<IReadOnlyList<Booking>> ListGroupAsync(Guid groupId, CancellationToken cancellationToken);

    /// <summary>Requests and prices that are still open although the customer already paid another provider of the same price request.</summary>
    Task<IReadOnlyList<Booking>> ListOpenBesideChosenAsync(int limit, CancellationToken cancellationToken);
}

public interface IExtraWorkRepository
{
    Task AddAsync(ExtraWork extra, CancellationToken cancellationToken);

    Task<ExtraWork?> FindAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>The extra of this job that waits for the customer, if any.</summary>
    Task<ExtraWork?> FindOpenAsync(Guid bookingId, CancellationToken cancellationToken);

    /// <summary>The job's extras, to read only, oldest first.</summary>
    Task<IReadOnlyList<ExtraWork>> ListAsync(Guid bookingId, CancellationToken cancellationToken);

    /// <summary>Extras by id, to read only: for the cards in the chat.</summary>
    Task<IReadOnlyList<ExtraWork>> FindManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);
}

public interface IQuotationRepository
{
    Task<Quotation?> FindByBookingAsync(Guid bookingId, CancellationToken cancellationToken);

    Task AddAsync(Quotation quotation, CancellationToken cancellationToken);

    /// <summary>Quotation versions by id with their lines, for the cards in the chat.</summary>
    Task<IReadOnlyList<QuotationVersion>> FindVersionsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>Which booking each quotation version is for, so a card in the chat can open the right one.</summary>
    Task<IReadOnlyDictionary<Guid, Guid>> FindVersionBookingsAsync(IReadOnlyCollection<Guid> versionIds, CancellationToken cancellationToken);
}

public interface ICommissionRates
{
    /// <summary>The rate in force now: provider rule, then category rule or override, then the global rule (see CommissionPolicy).</summary>
    Task<decimal> GetRateAsync(Guid providerId, Guid categoryId, DateTimeOffset now, CancellationToken cancellationToken);
}

public enum ProviderSort { Rating, Price, Response, Distance }

public sealed record ProviderSearchQuery(Guid? CategoryId, string? District, decimal? MinRating, decimal? MaxPrice, ProviderSort Sort, int Page, int PageSize)
{
    /// <summary>Where the job is: only providers who travel there, each with their distance.</summary>
    public MapPin? Near { get; init; }

    /// <summary>Also those who do not travel there, marked with <see cref="ProviderSearchItem.Serves"/> false.</summary>
    public bool Anywhere { get; init; }
}

public sealed record ProviderSearchItem(Guid ProviderId, string BusinessName, decimal RatingAvg, int RatingCount, decimal? FromPrice, string? Currency, int ServiceCount, int? AvgResponseMinutes)
{
    /// <summary>The provider's profile photo, as a link that expires after an hour; null without one. Set by the search handler.</summary>
    public string? PhotoUrl { get; init; }

    /// <summary>About how far the provider's base is from the place asked for, in whole kilometres; null when either is not known.</summary>
    public int? DistanceKm { get; init; }

    /// <summary>Whether they travel to the place asked for. Always true unless the search was for anywhere.</summary>
    public bool Serves { get; init; } = true;
}

public sealed record ProviderSearchPage(IReadOnlyList<ProviderSearchItem> Items, long Total, int Page, int PageSize);

public interface IProviderSearch
{
    Task<ProviderSearchPage> SearchAsync(ProviderSearchQuery query, CancellationToken cancellationToken);
}
