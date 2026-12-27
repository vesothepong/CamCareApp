using Microsoft.EntityFrameworkCore;
using CamCare.Application.Features.Reviews;

namespace CamCare.Infrastructure.Persistence;

/// <summary>
/// The reviews table, in SQL. Its triggers do the rest: a review of a booking that is not completed, or not the customer's,
/// is refused, and the provider's rating average and count are refreshed after every change.
/// </summary>
internal sealed class ReviewStore(AppDbContext db) : IReviewStore
{
    public async Task<MyReview?> FindForBookingAsync(Guid bookingId, CancellationToken cancellationToken)
    {
        var row = await db.Database.SqlQuery<MyReviewRow>($"""
            SELECT rating::int AS "Rating", comment AS "Comment", created_at AS "CreatedAt", reasons AS "Reasons"
            FROM reviews WHERE booking_id = {bookingId}
            """).FirstOrDefaultAsync(cancellationToken);
        return row is null ? null : new MyReview(row.Rating, row.Comment, row.CreatedAt) { Reasons = ReviewReasons.Read(row.Reasons) };
    }

    public async Task<bool> AddAsync(NewReview review, CancellationToken cancellationToken)
    {
        var rating = (short)review.Rating;
        var createdAt = review.CreatedAt.ToUniversalTime();
        var reasons = ReviewReasons.Text(review.Reasons);
        var added = await db.Database.ExecuteSqlAsync($"""
            INSERT INTO reviews (booking_id, customer_id, provider_id, rating, comment, reasons, created_at)
            VALUES ({review.BookingId}, {review.CustomerId}, {review.ProviderId}, {rating}, {review.Comment}::text, {reasons}, {createdAt})
            ON CONFLICT (booking_id) DO NOTHING
            """, cancellationToken);
        return added == 1;
    }

    public async Task<(IReadOnlyList<ReviewRecord> Items, int Total)> ListForProviderAsync(Guid providerId, int skip, int take, CancellationToken cancellationToken)
    {
        var total = await db.Database.SqlQuery<int>($"""
            SELECT count(*)::int AS "Value" FROM reviews WHERE provider_id = {providerId} AND NOT is_hidden
            """).SingleAsync(cancellationToken);
        if (total == 0)
        {
            return ([], 0);
        }

        var rows = await db.Database.SqlQuery<ReviewRow>($"""
            SELECT r.id AS "Id", CASE WHEN u.status = 'deleted' THEN NULL ELSE u.display_name END AS "DisplayName", r.rating::int AS "Rating", r.comment AS "Comment",
                   s.title_en AS "TitleEn", s.title_km AS "TitleKm", r.created_at AS "CreatedAt", r.reasons AS "Reasons"
            FROM reviews r
            JOIN bookings b ON b.id = r.booking_id
            JOIN services s ON s.id = b.service_id
            JOIN users u ON u.id = r.customer_id
            WHERE r.provider_id = {providerId} AND NOT r.is_hidden
            ORDER BY r.created_at DESC, r.id
            LIMIT {take} OFFSET {skip}
            """).ToListAsync(cancellationToken);

        return (rows.Select(r => new ReviewRecord(r.Id, r.DisplayName, r.Rating, r.Comment, r.TitleEn, r.TitleKm, r.CreatedAt) { Reasons = ReviewReasons.Read(r.Reasons) }).ToList(), total);
    }

    public Task<int> CountCompletedJobsAsync(Guid providerId, CancellationToken cancellationToken) =>
        db.Database.SqlQuery<int>($"""
            SELECT count(*)::int AS "Value" FROM bookings WHERE provider_id = {providerId} AND status = 'completed'
            """).SingleAsync(cancellationToken);
}

/// <summary>The reasons of a low rating, as the database stores them.</summary>
internal static class ReviewReasons
{
    private static readonly Dictionary<ReviewReason, string> Names = new()
    {
        [ReviewReason.Late] = "late",
        [ReviewReason.PoorWork] = "poor_work",
        [ReviewReason.Rude] = "rude",
        [ReviewReason.Mess] = "mess",
        [ReviewReason.Price] = "price",
        [ReviewReason.Other] = "other",
    };

    public static string[] Text(IReadOnlyList<ReviewReason> reasons) => reasons.Select(r => Names[r]).ToArray();

    public static IReadOnlyList<ReviewReason> Read(string[] stored) => Names.Where(n => stored.Contains(n.Value)).Select(n => n.Key).ToList();
}

internal sealed class MyReviewRow
{
    public int Rating { get; set; }

    public string? Comment { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string[] Reasons { get; set; } = [];
}

internal sealed class ReviewRow
{
    public Guid Id { get; set; }

    public string? DisplayName { get; set; }

    public int Rating { get; set; }

    public string? Comment { get; set; }

    public string? TitleEn { get; set; }

    public string? TitleKm { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string[] Reasons { get; set; } = [];
}
