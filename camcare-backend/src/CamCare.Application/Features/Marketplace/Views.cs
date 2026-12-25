using CamCare.Domain;
using CamCare.Domain.Bookings;
using CamCare.Domain.Catalog;
using CamCare.Domain.Quotations;

namespace CamCare.Application.Features.Marketplace;

public sealed record CategoryAdminView(Guid Id, string NameEn, string? NameKm, string? IconKey, BookingType DefaultBookingType, decimal? CommissionOverride, bool IsActive, int SortOrder, IReadOnlyList<string> RequiredDocuments)
{
    public static CategoryAdminView From(Category c) =>
        new(c.Id, c.NameEn, c.NameKm, c.IconKey, c.DefaultBookingType, c.CommissionOverride, c.IsActive, c.SortOrder, c.DocumentRules.Where(r => r.IsRequired).Select(r => r.DocType).OrderBy(d => d, StringComparer.Ordinal).ToList());
}

public sealed record ServiceView(Guid Id, Guid ProviderId, Guid CategoryId, string Title, string TitleEn, string? TitleKm, string? Description, BookingType BookingType, decimal? BasePrice, string Currency, int? DurationMinutes, bool IsActive)
{
    public static ServiceView From(ProviderService s, string language = "en") =>
        new(s.Id, s.ProviderId, s.CategoryId, Pick(language, s.TitleEn, s.TitleKm), s.TitleEn, s.TitleKm, s.Description, s.BookingType, s.BasePrice, s.Currency, s.DurationMinutes, s.IsActive);

    internal static string Pick(string language, string english, string? khmer) =>
        string.Equals(language, "km", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(khmer) ? khmer : english;
}

public sealed record SlotView(DateTimeOffset Start, DateTimeOffset End);

/// <summary>A time in the provider's hours: free to book, or already taken by another booking.</summary>
public sealed record SlotStateView(DateTimeOffset Start, DateTimeOffset End, bool Available);

/// <summary>
/// How many times are free on one day, out of the times in the provider's hours (0 of 0: closed). TooLate is true for
/// today when the provider works, but no job can still start with enough notice and finish within their hours.
/// </summary>
public sealed record DayAvailabilityView(DateOnly Date, int Free, int Total, bool TooLate = false);

/// <summary>
/// A booking as one participant sees it. The provider sees the full address only after accepting, and only the provider
/// sees the commission and their earnings.
/// </summary>
public sealed record BookingView(
    Guid Id,
    string Code,
    BookingStatus Status,
    BookingType BookingType,
    Guid ServiceId,
    Guid CustomerId,
    Guid ProviderId,
    string? AddressLine,
    string AddressDistrict,
    string? ProblemDescription,
    DateTimeOffset? ScheduledStart,
    DateTimeOffset? ScheduledEnd,
    decimal? Total,
    string Currency,
    decimal? CommissionAmount,
    decimal? ProviderEarnings,
    string? CancelReason,
    DateTimeOffset CreatedAt,
    DateTimeOffset StatusChangedAt)
{
    /// <summary>The service's title, in the language asked for. Set on the booking list and detail routes.</summary>
    public string? ServiceTitle { get; init; }

    /// <summary>Who the booking is with: the provider's business name for the customer, the customer's name for the provider.</summary>
    public string? OtherPartyName { get; init; }

    /// <summary>Where the booking's quotation stands (pending, revision_requested, …); null without a quotation. Set with the labels.</summary>
    public QuotationStatus? QuotationStatus { get; init; }

    /// <summary>How many other customers wait for the same time (only the provider sees it, on a waiting request). Set with the labels.</summary>
    public int OthersWaiting { get; init; }

    /// <summary>The time is held for another customer who is paying; if they don't pay, this request can still be accepted. Set with the labels.</summary>
    public bool TimeHeld { get; init; }

    /// <summary>A visit time the provider asked for, waiting for the customer's answer. The booked time stays until they accept.</summary>
    public DateTimeOffset? ProposedVisitStart { get; init; }

    public DateTimeOffset? ProposedVisitEnd { get; init; }

    public string? ProposedVisitReason { get; init; }

    /// <summary>For a cancelled booking: true when the provider cancelled it, false when the customer did. Null when nobody did.</summary>
    public bool? CancelledByProvider { get; init; }

    /// <summary>While the request waits for the provider: when it expires (2 hours of daytime, ending 1 hour before the job).</summary>
    public DateTimeOffset? RespondBy { get; init; }

    /// <summary>The exact place on the map, if the customer set it. Hidden with the address until the provider accepts.</summary>
    public decimal? Latitude { get; init; }

    public decimal? Longitude { get; init; }

    public static BookingView For(Booking b, Guid viewerId)
    {
        var isProvider = viewerId == b.ProviderId;
        var hideAddress = isProvider && b.Status == BookingStatus.Requested;
        return new BookingView(
            b.Id,
            b.Code,
            b.Status,
            b.BookingType,
            b.ServiceId,
            b.CustomerId,
            b.ProviderId,
            hideAddress ? null : b.AddressLine,
            b.AddressDistrict,
            b.ProblemDescription,
            b.ScheduledStart,
            b.ScheduledEnd,
            b.Total,
            b.Currency,
            isProvider ? b.CommissionAmount : null,
            isProvider && b.Total is { } total && b.CommissionAmount is { } commission ? total - commission : null,
            b.CancelReason,
            b.CreatedAt,
            b.StatusChangedAt)
        {
            CancelledByProvider = b.CancelledById is { } canceller ? canceller == b.ProviderId : null,
            ProposedVisitStart = b.ProposedVisitStart,
            ProposedVisitEnd = b.ProposedVisitEnd,
            ProposedVisitReason = b.ProposedVisitReason,
            RespondBy = b.RespondBy,
            Latitude = hideAddress ? null : b.Latitude,
            Longitude = hideAddress ? null : b.Longitude,
        };
    }
}

public sealed record QuotationLineView(LineKind Kind, string Description, decimal Quantity, decimal UnitPrice, decimal Amount);

public sealed record QuotationVersionView(Guid Id, int VersionNo, QuotationStatus Status, decimal Total, string Currency, DateTimeOffset ValidUntil, string? Note, DateTimeOffset? ProposedStart, DateTimeOffset? ProposedEnd, DateTimeOffset CreatedAt, IReadOnlyList<QuotationLineView> Lines);

public sealed record QuotationView(Guid Id, Guid BookingId, QuotationStatus Status, IReadOnlyList<QuotationVersionView> Versions)
{
    public static QuotationView From(Quotation q) => new(
        q.Id,
        q.BookingId,
        q.Status,
        q.Versions.OrderBy(v => v.VersionNo).Select(v => new QuotationVersionView(
            v.Id, v.VersionNo, v.Status, v.TotalAmount, v.Currency, v.ValidUntil, v.Note, v.ProposedStart, v.ProposedEnd, v.CreatedAt,
            v.Lines.Select(l => new QuotationLineView(l.Kind, l.Description, l.Quantity, l.UnitPriceAmount, l.AmountValue)).ToList())).ToList());
}
