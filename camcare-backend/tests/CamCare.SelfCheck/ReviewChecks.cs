using CamCare.Application.Abstractions;
using CamCare.Application.Features.Marketplace;
using CamCare.Application.Features.Reviews;
using CamCare.Domain;
using CamCare.Domain.Auth;
using CamCare.Domain.Bookings;
using CamCare.Domain.Common;

/// <summary>Reviews: only the customer of a finished job, once, 1 to 5 stars; short names; the provider page shows them.</summary>
internal static class ReviewChecks
{
    public static void Run(Action<string, Func<bool>> check, DateTimeOffset start)
    {
        var clock = new MarketClock(start);
        var m = new MemMarket();
        var store = new MemReviewStore(m);
        var ct = CancellationToken.None;
        var provider = Guid.NewGuid();
        var customer = Guid.NewGuid();
        m.AddProvider(provider, "Sokha Cool Air", verified: true, Guid.NewGuid(), start, Guid.NewGuid());

        Booking NewBooking(Guid who) =>
            Booking.Request(who, provider, Guid.NewGuid(), BookingType.FixedPrice, "USD", "House 12, Street 51", "Toul Kork", null, null,
                new TimeRange(start.AddDays(1), start.AddDays(1).AddHours(1)), start);

        Booking Finished(Guid who)
        {
            var b = NewBooking(who);
            b.Accept(25m, 10m, start);
            b.MarkPaid(hasSucceededPayment: true, start);
            b.Start(start.AddDays(1));
            b.MarkDone(start.AddDays(1).AddHours(1));
            b.Confirm(start.AddDays(1).AddHours(2));
            m.Bookings.Add(b);
            return b;
        }

        ReviewHandler Handler(Guid? who, string role = Roles.Customer) => new(new TestUser(who, [role]), m, store, m.Providers, clock);

        var done = Finished(customer);
        var waiting = NewBooking(customer);
        m.Bookings.Add(waiting);
        var someoneElses = Finished(Guid.NewGuid());

        var before = Handler(customer).GetForBookingAsync(done.Id, ct).Result;
        check("reviews: a finished job can be reviewed by its customer", () => before.IsSuccess && before.Value!.CanReview && before.Value.Review is null);

        var notYet = Handler(customer).PostAsync(waiting.Id, new ReviewRequest(5, "Great"), ct).Result;
        check("reviews: a job that is not finished cannot be reviewed (409 review.not_finished)", () => notYet.Failure?.Code == "review.not_finished");
        check("reviews: an unfinished job shows no rating card", () => !Handler(customer).GetForBookingAsync(waiting.Id, ct).Result.Value!.CanReview);

        var stranger = Handler(customer).PostAsync(someoneElses.Id, new ReviewRequest(5, null), ct).Result;
        check("reviews: another customer's booking looks like it does not exist (404)", () => stranger.Failure?.Code == "booking.not_found");

        check("reviews: 0 and 6 stars are refused", () =>
            Handler(customer).PostAsync(done.Id, new ReviewRequest(0, null), ct).Result.Failure?.Code == "review.rating"
            && Handler(customer).PostAsync(done.Id, new ReviewRequest(6, null), ct).Result.Failure?.Code == "review.rating");
        check("reviews: a comment over 1000 characters is refused", () =>
            Handler(customer).PostAsync(done.Id, new ReviewRequest(4, new string('a', 1001)), ct).Result.Failure?.Code == "review.comment");
        check("reviews: someone signed out is refused", () =>
            Handler(null).PostAsync(done.Id, new ReviewRequest(4, null), ct).Result.Failure?.Code == "auth.required");

        check("reviews: 1 to 3 stars need a reason (422 review.reasons)", () =>
            Enumerable.Range(1, 3).All(stars => Handler(customer).PostAsync(done.Id, new ReviewRequest(stars, "It was bad", []), ct).Result.Failure?.Code == "review.reasons"));
        check("reviews: 'something else' needs a few words (422 review.other)", () =>
            Handler(customer).PostAsync(done.Id, new ReviewRequest(2, " ", [ReviewReason.Late, ReviewReason.Other]), ct).Result.Failure?.Code == "review.other");
        var lowJob = Finished(Guid.Parse("00000000-0000-4000-8000-00000000abcd"));
        var low = Handler(lowJob.CustomerId).PostAsync(lowJob.Id, new ReviewRequest(3, null, [ReviewReason.Price, ReviewReason.Late, ReviewReason.Late]), ct).Result;
        check("reviews: reasons are kept once each, in the order of the list, without words", () =>
            low.IsSuccess && low.Value!.Comment is null && low.Value.Reasons.SequenceEqual([ReviewReason.Late, ReviewReason.Price]));
        store.All.Clear();
        m.Bookings.Remove(lowJob);

        var posted = Handler(customer).PostAsync(done.Id, new ReviewRequest(5, "  Came on time and cleaned both units.  "), ct).Result;
        check("reviews: the customer posts 5 stars with a trimmed comment", () =>
            posted.IsSuccess && posted.Value!.Rating == 5 && posted.Value.Comment == "Came on time and cleaned both units.");
        check("reviews: one review is stored for the job", () => store.All.Count == 1);

        var again = Handler(customer).PostAsync(done.Id, new ReviewRequest(1, "Changed my mind", [ReviewReason.Late]), ct).Result;
        check("reviews: only one review per job (409 review.exists)", () => again.Failure?.Code == "review.exists");

        var after = Handler(customer).GetForBookingAsync(done.Id, ct).Result.Value!;
        check("reviews: after posting, the booking shows the review instead of the rating card", () => !after.CanReview && after.Review?.Rating == 5);

        var page = Handler(null).ListAsync(provider, "en", 1, 20, ct).Result;
        check("reviews: anyone can read a provider's reviews, with a short name only", () =>
            page.IsSuccess && page.Value!.Total == 1 && page.Value.Items[0].AuthorName == "Srey P." && page.Value.Items[0].ServiceTitle == "AC cleaning");
        check("reviews: the service title follows the language", () =>
            Handler(null).ListAsync(provider, "km", 1, 20, ct).Result.Value!.Items[0].ServiceTitle == "សម្អាតម៉ាស៊ីនត្រជាក់");
        check("reviews: page size over 50 is refused", () => Handler(null).ListAsync(provider, "en", 1, 51, ct).Result.Failure?.Code == "reviews.paging");
        check("reviews: an unknown provider has no reviews page (404)", () => Handler(null).ListAsync(Guid.NewGuid(), "en", 1, 20, ct).Result.Failure?.Code == "provider.not_found");

        check("reviews: short names", () =>
            ReviewHandler.ShortName("Srey Pov Chan") == "Srey P." && ReviewHandler.ShortName("dara") == "dara"
            && ReviewHandler.ShortName("  ") == "CamCare customer" && ReviewHandler.ShortName(null) == "CamCare customer");

        var profile = new DiscoveryHandler(m, m.Providers, m, m, m, store, new CamCare.Application.Features.Trust.ProviderPhotoLinks(new MemTrustStore(m, new MemUsers(), store), new MemStorage()), clock).GetProfileAsync(provider, "en", ct).Result;
        check("reviews: the provider page counts finished jobs and shows the newest reviews", () =>
            profile.IsSuccess && profile.Value!.CompletedJobs == 2 && profile.Value.RecentReviews.Count == 1 && profile.Value.RecentReviews[0].Rating == 5);
    }
}
