using CamCare.Application.Abstractions;
using CamCare.Application.Common;
using CamCare.Application.Features.Marketplace;
using CamCare.Domain;

namespace CamCare.Application.Features.Reviews;

/// <summary>What went wrong, for a rating of 1 to 3 stars. Customers tap one or more.</summary>
public enum ReviewReason { Late, PoorWork, Rude, Mess, Price, Other }

/// <summary>A review as others see it: the reviewer's short name, never their full name or phone.</summary>
public sealed record ReviewView(Guid Id, string AuthorName, int Rating, string? Comment, string ServiceTitle, DateTimeOffset CreatedAt)
{
    public IReadOnlyList<ReviewReason> Reasons { get; init; } = [];
}

public sealed record ReviewPage(IReadOnlyList<ReviewView> Items, int Total, int Page, int PageSize);

/// <summary>The customer's own review of one booking.</summary>
public sealed record MyReview(int Rating, string? Comment, DateTimeOffset CreatedAt)
{
    public IReadOnlyList<ReviewReason> Reasons { get; init; } = [];
}

/// <summary>Whether the customer can still review a booking, and their review if they wrote one.</summary>
public sealed record BookingReviewState(bool CanReview, MyReview? Review);

public sealed record ReviewRequest(int Rating, string? Comment, IReadOnlyList<ReviewReason>? Reasons = null);

public sealed record NewReview(Guid BookingId, Guid CustomerId, Guid ProviderId, int Rating, string? Comment, DateTimeOffset CreatedAt)
{
    public IReadOnlyList<ReviewReason> Reasons { get; init; } = [];
}

/// <summary>A stored review with what the page needs to show it. Hidden reviews are never returned.</summary>
public sealed record ReviewRecord(Guid Id, string? DisplayName, int Rating, string? Comment, string? ServiceTitleEn, string? ServiceTitleKm, DateTimeOffset CreatedAt)
{
    public IReadOnlyList<ReviewReason> Reasons { get; init; } = [];
}

/// <summary>
/// The reviews table (BR-11). The database keeps each provider's rating average and count up to date by itself,
/// and refuses a review of a booking that is not the customer's or not completed.
/// </summary>
public interface IReviewStore
{
    Task<MyReview?> FindForBookingAsync(Guid bookingId, CancellationToken cancellationToken);

    /// <summary>Saves the review. False when this booking already has one.</summary>
    Task<bool> AddAsync(NewReview review, CancellationToken cancellationToken);

    /// <summary>Visible reviews of a provider, newest first, with the total count.</summary>
    Task<(IReadOnlyList<ReviewRecord> Items, int Total)> ListForProviderAsync(Guid providerId, int skip, int take, CancellationToken cancellationToken);

    /// <summary>Bookings of this provider that are finished and confirmed by the customer.</summary>
    Task<int> CountCompletedJobsAsync(Guid providerId, CancellationToken cancellationToken);
}

/// <summary>Customers rate a finished job from 1 to 5 stars, once; everyone can read a provider's reviews (UC-15).</summary>
public sealed class ReviewHandler(ICurrentUser user, IBookingRepository bookings, IReviewStore reviews, IProviderApplicationRepository providers, IClock clock)
{
    public const int MaxCommentLength = 1000;
    public const int MaxPageSize = 50;

    /// <summary>From this many stars down, the customer says what went wrong.</summary>
    public const int LowRating = 3;

    /// <summary>"Something else" says nothing by itself, so it needs a few words.</summary>
    public const int MinOtherLength = 5;

    public async Task<Result<MyReview>> PostAsync(Guid bookingId, ReviewRequest request, CancellationToken cancellationToken)
    {
        if (Guard.SignedIn(user, out var customerId) is { } signedOut)
        {
            return Guard.Fail<MyReview>(signedOut);
        }

        if (request.Rating is < 1 or > 5)
        {
            return Result.Fail<MyReview>(ErrorKind.Validation, "review.rating", "Choose from 1 to 5 stars.");
        }

        var comment = string.IsNullOrWhiteSpace(request.Comment) ? null : request.Comment.Trim();
        if (comment is { Length: > MaxCommentLength })
        {
            return Result.Fail<MyReview>(ErrorKind.Validation, "review.comment", $"Keep the review to {MaxCommentLength} characters or fewer.");
        }

        // Kept in the order of the list, once each. A good rating has none, also when the customer changed their mind about the stars.
        var reasons = request.Rating > LowRating ? [] : (request.Reasons ?? []).Where(Enum.IsDefined).Distinct().Order().ToList();
        if (request.Rating <= LowRating && reasons.Count == 0)
        {
            return Result.Fail<MyReview>(ErrorKind.Validation, "review.reasons", "Tap at least one reason, so the provider can do better.");
        }

        if (reasons.Contains(ReviewReason.Other) && (comment is null || comment.Length < MinOtherLength))
        {
            return Result.Fail<MyReview>(ErrorKind.Validation, "review.other", "Say in a few words what went wrong.");
        }

        var booking = await bookings.FindAsync(bookingId, cancellationToken);
        if (booking is null || booking.CustomerId != customerId)
        {
            return Guard.NotFound<MyReview>("booking");
        }

        if (booking.Status != BookingStatus.Completed)
        {
            return Result.Fail<MyReview>(ErrorKind.Conflict, "review.not_finished", "You can review a job once it is finished and you have confirmed it.");
        }

        if (await reviews.FindForBookingAsync(bookingId, cancellationToken) is not null)
        {
            return Result.Fail<MyReview>(ErrorKind.Conflict, "review.exists", "You already reviewed this job.");
        }

        var now = clock.UtcNow;
        if (!await reviews.AddAsync(new NewReview(bookingId, customerId, booking.ProviderId, request.Rating, comment, now) { Reasons = reasons }, cancellationToken))
        {
            return Result.Fail<MyReview>(ErrorKind.Conflict, "review.exists", "You already reviewed this job.");
        }

        return Result.Ok(new MyReview(request.Rating, comment, now) { Reasons = reasons });
    }

    /// <summary>For the booking screen: show the rating card, or the review already written. Only the booking's customer sees it.</summary>
    public async Task<Result<BookingReviewState>> GetForBookingAsync(Guid bookingId, CancellationToken cancellationToken)
    {
        if (Guard.SignedIn(user, out var customerId) is { } signedOut)
        {
            return Guard.Fail<BookingReviewState>(signedOut);
        }

        var booking = await bookings.FindAsync(bookingId, cancellationToken);
        if (booking is null || booking.CustomerId != customerId)
        {
            return Guard.NotFound<BookingReviewState>("booking");
        }

        var mine = await reviews.FindForBookingAsync(bookingId, cancellationToken);
        return Result.Ok(new BookingReviewState(mine is null && booking.Status == BookingStatus.Completed, mine));
    }

    public async Task<Result<ReviewPage>> ListAsync(Guid providerId, string language, int page, int pageSize, CancellationToken cancellationToken)
    {
        if (page < 1 || pageSize is < 1 or > MaxPageSize)
        {
            return Result.Fail<ReviewPage>(ErrorKind.Validation, "reviews.paging", $"Use a page of 1 or more and a page size from 1 to {MaxPageSize}.");
        }

        var provider = await providers.FindAsync(providerId, cancellationToken);
        if (provider is null || provider.Status != ProviderStatus.Verified)
        {
            return Guard.NotFound<ReviewPage>("provider");
        }

        var (items, total) = await reviews.ListForProviderAsync(providerId, (page - 1) * pageSize, pageSize, cancellationToken);
        return Result.Ok(new ReviewPage(items.Select(r => ToView(r, language)).ToList(), total, page, pageSize));
    }

    /// <summary>A review whose author deleted their account keeps its stars and words, but no name.</summary>
    public static ReviewView ToView(ReviewRecord record, string language) => new(
        record.Id,
        record.DisplayName is null ? (language == "km" ? "អតិថិជនពីមុន" : "Former customer") : ShortName(record.DisplayName),
        record.Rating,
        record.Comment,
        (language == "km" && !string.IsNullOrWhiteSpace(record.ServiceTitleKm) ? record.ServiceTitleKm : record.ServiceTitleEn) ?? "Service",
        record.CreatedAt)
    {
        Reasons = record.Reasons,
    };

    /// <summary>"Srey Pov Chan" becomes "Srey P.": enough to feel real, not enough to find someone.</summary>
    public static string ShortName(string? displayName)
    {
        var parts = (displayName ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length switch
        {
            0 => "CamCare customer",
            1 => parts[0],
            _ => $"{parts[0]} {char.ToUpperInvariant(parts[1][0])}.",
        };
    }
}
