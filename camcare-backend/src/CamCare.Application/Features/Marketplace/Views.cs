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
    /// <summary>The customer books it at once by paying, without waiting for an answer. Set on the public provider page.</summary>
    public bool InstantBooking { get; init; }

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
/// A booking as one participant sees it. The provider sees the full address only after the customer paid, and only the provider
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

    /// <summary>How many providers got the same price request; 1 for any other booking. Set with the labels.</summary>
    public int AskedProviders { get; init; } = 1;

    /// <summary>The price request this booking belongs to, when several providers were asked. Only the customer sees it.</summary>
    public Guid? RequestGroupId { get; init; }

    /// <summary>Closed by itself, because the customer paid another provider they had asked for a price.</summary>
    public bool ChoseAnother { get; init; }

    /// <summary>For a cancelled booking: true when the provider cancelled it, false when the customer did. Null when nobody did.</summary>
    public bool? CancelledByProvider { get; init; }

    /// <summary>The job is a day late and nobody started it or marked it done: the customer is asked if it was done.</summary>
    public bool AskDone { get; init; }

    /// <summary>A paid job: when the provider said they are coming.</summary>
    public DateTimeOffset? ProviderConfirmedAt { get; init; }

    /// <summary>For the provider: from when "I'm coming" can be said. Null when it was said, or there is nothing to say.</summary>
    public DateTimeOffset? ConfirmFrom { get; init; }

    /// <summary>From when the customer sees that the provider has not confirmed, and can cancel for free.</summary>
    public DateTimeOffset? UnconfirmedFrom { get; init; }

    /// <summary>For the provider: from when a job that was not started is late.</summary>
    public DateTimeOffset? LateFrom { get; init; }

    /// <summary>For the customer: from when they are asked if the provider came.</summary>
    public DateTimeOffset? AskCameFrom { get; init; }

    /// <summary>While the request waits for the provider: when it expires (2 hours of daytime, 6 for a price request, ending 1 hour before the job).</summary>
    public DateTimeOffset? RespondBy { get; init; }

    /// <summary>The exact place on the map, if the customer set it. Hidden from the provider together with the address.</summary>
    public decimal? Latitude { get; init; }

    public decimal? Longitude { get; init; }

    /// <summary>Photos the customer sent with a price request, as links that work for a short time. Only on the detail route.</summary>
    public IReadOnlyList<string>? Photos { get; init; }

    /// <summary>For the provider: how far the job is from their base, in whole kilometres. Only on the detail route.</summary>
    public int? DistanceKm { get; init; }

    /// <summary>A provider sees where a job is only after the customer paid for it, so every job stays in the app.</summary>
    private static bool AddressHidden(Booking b) =>
        b.Status is not (BookingStatus.Paid or BookingStatus.InProgress or BookingStatus.AwaitingConfirmation
            or BookingStatus.Completed or BookingStatus.Disputed or BookingStatus.Refunded);

    public static BookingView For(Booking b, Guid viewerId)
    {
        var isProvider = viewerId == b.ProviderId;
        var hideAddress = isProvider && AddressHidden(b);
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
            RespondBy = b.RespondBy,
            AskDone = b.IsAsked,
            ProviderConfirmedAt = b.ProviderConfirmedAt,
            ConfirmFrom = isProvider ? b.ConfirmFrom : null,
            UnconfirmedFrom = b.UnconfirmedFrom,
            LateFrom = isProvider ? b.LateFrom : null,
            AskCameFrom = isProvider ? null : b.NobodyCameFrom,
            RequestGroupId = isProvider ? null : b.RequestGroupId,
            ChoseAnother = Bookings.ChosenProviders.ClosedBy(b),
            Latitude = hideAddress ? null : b.Latitude,
            Longitude = hideAddress ? null : b.Longitude,
        };
    }
}

public sealed record QuotationLineView(LineKind Kind, string Description, decimal Quantity, decimal UnitPrice, decimal Amount)
{
    /// <summary>The lines as every screen shows them: the work first, then the parts.</summary>
    public static IReadOnlyList<QuotationLineView> ListFor(QuotationVersion version) => version.Lines
        .OrderBy(l => l.Kind == LineKind.Material)
        .Select(l => new QuotationLineView(l.Kind, l.Description, l.Quantity, l.UnitPriceAmount, l.AmountValue))
        .ToList();
}

public sealed record QuotationVersionView(Guid Id, int VersionNo, QuotationStatus Status, decimal Total, string Currency, DateTimeOffset ValidUntil, string? Note, DateTimeOffset? ProposedStart, DateTimeOffset? ProposedEnd, DateTimeOffset CreatedAt, IReadOnlyList<QuotationLineView> Lines)
{
    /// <summary>Set when this price waits for an answer and is for another time: the time the customer knows.</summary>
    public DateTimeOffset? PreviousStart { get; init; }

    /// <summary>With <see cref="PreviousStart"/>: only the time changed, the total is the same as before.</summary>
    public bool SamePrice { get; init; }
}

public sealed record QuotationView(Guid Id, Guid BookingId, QuotationStatus Status, IReadOnlyList<QuotationVersionView> Versions)
{
    /// <param name="asked">The time the customer asked for (the booking's time until they accept a price).</param>
    public static QuotationView From(Quotation q, DateTimeOffset? asked) => new(
        q.Id,
        q.BookingId,
        q.Status,
        q.Versions.OrderBy(v => v.VersionNo).Select(v => Version(q, v, asked)).ToList());

    private static QuotationVersionView Version(Quotation q, QuotationVersion v, DateTimeOffset? asked)
    {
        var change = TimeChange.For(v, q.Versions.FirstOrDefault(p => p.Id == v.SupersedesId), asked);
        return new QuotationVersionView(
            v.Id, v.VersionNo, v.Status, v.TotalAmount, v.Currency, v.ValidUntil, v.Note, v.ProposedStart, v.ProposedEnd, v.CreatedAt, QuotationLineView.ListFor(v))
        {
            PreviousStart = change?.From,
            SamePrice = change?.SamePrice ?? false,
        };
    }
}
