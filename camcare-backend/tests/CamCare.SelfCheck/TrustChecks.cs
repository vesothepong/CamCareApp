using CamCare.Application.Abstractions;
using CamCare.Application.Features.Admin;
using CamCare.Application.Features.Alerts;
using CamCare.Application.Features.Marketplace;
using CamCare.Application.Features.Reviews;
using CamCare.Application.Features.Trust;
using CamCare.Domain;
using CamCare.Domain.Auth;
using CamCare.Domain.Bookings;
using CamCare.Domain.Common;
using CamCare.Domain.Scheduling;

/// <summary>Step 2, trust: provider photos, reports, review moderation and what customers see on a provider page.</summary>
internal static class TrustChecks
{
    public static void Run(Action<string, Func<bool>> check, DateTimeOffset start)
    {
        var ct = CancellationToken.None;
        var clock = new MarketClock(start);
        var m = new MemMarket();
        var users = new MemUsers();
        var reviews = new MemReviewStore(m);
        var trust = new MemTrustStore(m, users, reviews);
        var files = new MemStorage();
        var links = new ProviderPhotoLinks(trust, files);
        var alerts = new RecordingAlerts();
        var tokens = new MemTokens();

        var customerUser = User.RegisterWithPhone(Phone("+85512800001"), "Srey Pov Chan", start);
        var providerUser = User.RegisterWithPhone(Phone("+85512800002"), "Dara", start);
        var otherUser = User.RegisterWithPhone(Phone("+85512800003"), "Stranger", start);
        users.All.AddRange([customerUser, providerUser, otherUser]);
        var customer = customerUser.Id;
        var provider = providerUser.Id;
        var admin = Guid.NewGuid();
        m.AddProvider(provider, "Dara Cool Air", verified: true, admin, start, Guid.NewGuid());

        ProviderPhotoHandler Photos(Guid? who, string role = Roles.Provider, bool mfa = false) =>
            new(new TestUser(who, [role], mfa ? [AuthMethods.Password, AuthMethods.Mfa] : [AuthMethods.Otp]), m.Providers, trust, files, links, m, m, clock);

        var jpeg = TestImages.JpegWithGps(1);
        var png = TestImages.PngWithText();

        // ---------- Photos ----------
        check("photos: a customer cannot manage provider photos",
            () => Photos(customer, Roles.Customer).GetMineAsync(ct).Result.Failure?.Code == "auth.provider_required");
        check("photos: a provider without an application is told to apply first",
            () => Photos(otherUser.Id).GetMineAsync(ct).Result.Failure?.Code == "provider.not_found");

        var first = Photos(provider).AddAsync(PhotoKind.Profile, jpeg, null, ct).Result;
        var firstKey = trust.Photos.Single().FileKey;
        check("photos: a profile photo is stored, cleaned, and shown with a link that lasts an hour",
            () => first.IsSuccess && first.Value!.Profile is { } p && p.Url.Contains("expires=3600", StringComparison.Ordinal)
                  && files.Files.ContainsKey(firstKey) && firstKey.StartsWith($"provider-photos/{provider:N}/", StringComparison.Ordinal));

        var second = Photos(provider).AddAsync(PhotoKind.Profile, png, "ignored for a profile photo", ct).Result;
        check("photos: a new profile photo replaces the old one, and the old file is removed",
            () => second.IsSuccess && trust.Photos.Count(x => x.Kind == PhotoKind.Profile) == 1 && !files.Files.ContainsKey(firstKey)
                  && trust.Photos.Single(x => x.Kind == PhotoKind.Profile).Caption is null);

        var work = Photos(provider).AddAsync(PhotoKind.Work, jpeg, "  Indoor unit before and after  ", ct).Result;
        check("photos: a work photo keeps its trimmed caption",
            () => work.IsSuccess && work.Value!.Work.Count == 1 && work.Value.Work[0].Caption == "Indoor unit before and after" && work.Value.MaxWork == 8);
        check("photos: a caption over 120 characters is refused",
            () => Photos(provider).AddAsync(PhotoKind.Work, jpeg, new string('a', 121), ct).Result.Failure?.Code == "photo.caption");
        check("photos: a file that is not a JPEG or PNG is refused",
            () => Throws<DomainException>(() => Photos(provider).AddAsync(PhotoKind.Work, TestImages.ScanData, null, ct).GetAwaiter().GetResult(), "photo.type"));

        for (var i = 0; i < 7; i++)
        {
            _ = Photos(provider).AddAsync(PhotoKind.Work, jpeg, null, ct).Result;
        }

        check("photos: a ninth work photo is refused (at most 8)",
            () => Photos(provider).AddAsync(PhotoKind.Work, jpeg, null, ct).Result.Failure?.Code == "photo.limit" && trust.Photos.Count(x => x.Kind == PhotoKind.Work) == 8);

        var toDelete = trust.Photos.First(x => x.Kind == PhotoKind.Work);
        check("photos: another provider cannot delete my photo",
            () => Photos(otherUser.Id).DeleteAsync(toDelete.Id, ct).Result.Failure?.Code is "provider.not_found" or "photo.not_found");
        var deleted = Photos(provider).DeleteAsync(toDelete.Id, ct).Result;
        check("photos: deleting my photo removes the record and the file",
            () => deleted.IsSuccess && deleted.Value!.Work.Count == 7 && !files.Files.ContainsKey(toDelete.FileKey));

        var removable = trust.Photos.First(x => x.Kind == PhotoKind.Work);
        check("photos: removing a provider's photo needs an admin with a second factor",
            () => Photos(admin, Roles.Admin).RemoveAsAdminAsync(provider, removable.Id, ct).Result.Failure?.Code == "auth.admin_mfa_required");
        var removed = Photos(admin, Roles.Admin, mfa: true).RemoveAsAdminAsync(provider, removable.Id, ct).Result;
        check("photos: an admin removes a photo that breaks the rules, and the file goes too",
            () => removed.IsSuccess && removed.Value!.Work.Count == 6 && !files.Files.ContainsKey(removable.FileKey));
        check("photos: an admin sees any provider's photos",
            () => Photos(admin, Roles.Admin, mfa: true).GetForAdminAsync(provider, ct).Result.Value?.Profile is not null);

        // ---------- What customers see ----------
        var discovery = new DiscoveryHandler(m, m.Providers, m, m, m, reviews, links, clock);
        var page = discovery.GetProfileAsync(provider, "en", ct).Result;
        check("provider page: shows the profile photo, the work photos and what CamCare checked",
            () => page.IsSuccess && page.Value!.PhotoUrl is not null && page.Value.WorkPhotos.Count == 6
                  && page.Value.CheckedDocuments.SequenceEqual(["certificate_or_reference", "national_id"]));
        var urls = links.ProfileUrlsAsync([provider, otherUser.Id], ct).Result;
        check("search: profile photo links are looked up for a page of results at once (none for a provider without one)",
            () => urls.Count == 1 && urls.ContainsKey(provider));

        // ---------- Reports ----------
        Booking Finished(Guid who)
        {
            var b = Booking.Request(who, provider, Guid.NewGuid(), BookingType.FixedPrice, "USD", "House 12, Street 51", "Toul Kork", null, null,
                new TimeRange(start.AddDays(1), start.AddDays(1).AddHours(1)), start);
            b.Accept(25m, 3m, start);
            b.MarkPaid(hasSucceededPayment: true, start);
            b.Start(start.AddDays(1));
            b.MarkDone(start.AddDays(1).AddHours(1));
            b.Confirm(start.AddDays(1).AddHours(2));
            m.Bookings.Add(b);
            return b;
        }

        var booking = Finished(customer);
        ReportHandler Reports(Guid? who) => new(new TestUser(who, [Roles.Customer, Roles.Provider]), m, trust, alerts, clock);

        check("reports: signing in is needed",
            () => Reports(null).FileAsync(new ReportRequest(booking.Id, null, ReportReason.Rude, null), ct).Result.Failure?.Code == "auth.required");
        check("reports: someone outside the booking cannot report on it",
            () => Reports(otherUser.Id).FileAsync(new ReportRequest(booking.Id, null, ReportReason.Rude, null), ct).Result.Failure?.Code == "booking.not_found");
        check("reports: a customer cannot use a review reason on a booking",
            () => Reports(customer).FileAsync(new ReportRequest(booking.Id, null, ReportReason.FakeReview, null), ct).Result.Failure?.Code == "report.reason");
        check("reports: a provider cannot report a customer for an unfair price",
            () => Reports(provider).FileAsync(new ReportRequest(booking.Id, null, ReportReason.UnfairPrice, null), ct).Result.Failure?.Code == "report.reason");
        check("reports: \"other\" needs a sentence of details",
            () => Reports(customer).FileAsync(new ReportRequest(booking.Id, null, ReportReason.Other, "bad"), ct).Result.Failure?.Code == "report.details");

        var filed = Reports(customer).FileAsync(new ReportRequest(booking.Id, null, ReportReason.PayOutside, "  He asked for cash to skip the app.  "), ct).Result;
        check("reports: the customer reports the provider for asking to be paid outside the app",
            () => filed.IsSuccess && filed.Value!.Status == ReportStatus.Open && filed.Value.BookingId == booking.Id
                  && trust.Reports.Single().ReportedUserId == provider && trust.Reports.Single().Details == "He asked for cash to skip the app.");
        check("reports: the reporter is told the report arrived (and to call 117 if in danger)",
            () => alerts.Reported.Contains((customer, ReportAlert.Received)) && AlertTexts.ForReport(ReportAlert.Received, "en", "CC-1").Body!.Contains("117", StringComparison.Ordinal));
        check("reports: a second open report on the same booking is refused",
            () => Reports(customer).FileAsync(new ReportRequest(booking.Id, null, ReportReason.Rude, null), ct).Result.Failure?.Code == "report.open");

        var unsafeBooking = Finished(customer);
        var unsafeReport = Reports(customer).FileAsync(new ReportRequest(unsafeBooking.Id, null, ReportReason.Unsafe, "He was drunk."), ct).Result;

        reviews.All.Add((Guid.NewGuid(), new NewReview(booking.Id, customer, provider, 1, "This man is a thief, call 012 345 678", start.AddDays(2))));
        var reviewId = reviews.All[^1].Id;
        check("reports: a customer cannot report a review (only the reviewed provider can)",
            () => Reports(customer).FileAsync(new ReportRequest(booking.Id, reviewId, ReportReason.FakeReview, null), ct).Result.Failure?.Code == "review.not_found");
        check("reports: a review cannot be reported for a booking reason such as a no-show",
            () => Reports(provider).FileAsync(new ReportRequest(booking.Id, reviewId, ReportReason.NoShow, null), ct).Result.Failure?.Code == "report.reason");
        var reviewReport = Reports(provider).FileAsync(new ReportRequest(booking.Id, reviewId, ReportReason.AbusiveReview, "Insults and a phone number."), ct).Result;
        check("reports: the provider reports an abusive review of their work; the author is the reported person",
            () => reviewReport.IsSuccess && trust.Reports.Single(r => r.ReviewId == reviewId).ReportedUserId == customer);
        check("reports: a review can be named on its own (its booking is found from it); here it is already reported",
            () => Reports(provider).FileAsync(new ReportRequest(null, reviewId, ReportReason.FakeReview, null), ct).Result.Failure?.Code == "report.open");
        check("reports: a report names a booking or a review",
            () => Reports(provider).FileAsync(new ReportRequest(null, null, ReportReason.Rude, null), ct).Result.Failure?.Code == "report.subject");
        check("reports: the provider can still report the customer on that booking (a separate report)",
            () => Reports(provider).FileAsync(new ReportRequest(booking.Id, null, ReportReason.Rude, null), ct).Result.IsSuccess);

        for (var i = 0; i < 3; i++)
        {
            _ = Reports(customer).FileAsync(new ReportRequest(Finished(customer).Id, null, ReportReason.Late, null), ct).Result;
        }

        check("reports: after 5 reports in a day, more are refused",
            () => Reports(customer).FileAsync(new ReportRequest(Finished(customer).Id, null, ReportReason.Late, null), ct).Result.Failure?.Code == "report.limit"
                  && Reports(customer).FileAsync(new ReportRequest(Finished(customer).Id, null, ReportReason.Late, null), ct).Result.Failure?.Code == "report.limit");
        clock.Advance(TimeSpan.FromDays(1).Add(TimeSpan.FromMinutes(1)));
        check("reports: the next day, reporting works again",
            () => Reports(customer).FileAsync(new ReportRequest(Finished(customer).Id, null, ReportReason.Late, null), ct).Result.IsSuccess);
        var mine = Reports(customer).MineAsync(ct).Result;
        check("reports: a person sees their own reports, newest first", () => mine.IsSuccess && mine.Value!.Count == 6 && mine.Value[0].Reason == ReportReason.Late);

        // ---------- The admin's queue ----------
        var statusHandler = new SetUserStatusHandler(new TestUser(admin, [Roles.Admin], [AuthMethods.Password, AuthMethods.Mfa]), users, m.Providers, tokens,
            new StubAdminQueries(users), m, m, clock);
        AdminReportHandler Queue(bool mfa = true) =>
            new(new TestUser(admin, [Roles.Admin], mfa ? [AuthMethods.Password, AuthMethods.Mfa] : [AuthMethods.Password]), trust, statusHandler, alerts, m, m, clock);

        check("admin reports: an admin without a second factor is refused",
            () => Queue(mfa: false).ListAsync(null, null, null, null, ct).Result.Failure?.Code == "auth.admin_mfa_required");
        var queue = Queue().ListAsync(ReportStatus.Open, null, 1, 50, ct).Result;
        check("admin reports: open reports come with the safety report first",
            () => queue.IsSuccess && queue.Value!.Items[0].Id == unsafeReport.Value!.Id && queue.Value.Total == trust.Reports.Count(r => r.Status == ReportStatus.Open));

        var cashReport = trust.Reports.First(r => r.Reason == ReportReason.PayOutside).Id;
        check("admin reports: a decision needs a note",
            () => Queue().DecideAsync(cashReport, new ReportDecision(ReportOutcome.Warned, " "), ct).Result.Failure?.Code == "report.note");
        check("admin reports: hiding a review is only for a report about a review",
            () => Queue().DecideAsync(cashReport, new ReportDecision(ReportOutcome.ReviewHidden, "No."), ct).Result.Failure?.Code == "report.outcome");
        var warned = Queue().DecideAsync(cashReport, new ReportDecision(ReportOutcome.Warned, "First warning about cash payments."), ct).Result;
        check("admin reports: a warning closes the report; the provider is warned and the customer told it was acted on",
            () => warned.IsSuccess && warned.Value!.Status == ReportStatus.Closed && warned.Value.Outcome == ReportOutcome.Warned
                  && alerts.Reported.Contains((provider, ReportAlert.Warning)) && alerts.Reported.Contains((customer, ReportAlert.ActionTaken)));
        check("admin reports: a closed report cannot be decided again",
            () => Queue().DecideAsync(cashReport, new ReportDecision(ReportOutcome.NoAction, "Again"), ct).Result.Failure?.Code == "report.closed");
        check("admin reports: the next report against the same person shows the earlier action",
            () => Queue().ListAsync(ReportStatus.Open, null, 1, 50, ct).Result.Value!.Items.First(r => r.ReportedUserId == provider).ActionsAgainst == 1);

        var hidden = Queue().DecideAsync(reviewReport.Value!.Id, new ReportDecision(ReportOutcome.ReviewHidden, "Insults and a phone number."), ct).Result;
        check("admin reports: hiding the reported review takes it off the provider page and tells its author",
            () => hidden.IsSuccess && hidden.Value!.ReviewHidden == true && reviews.Hidden.ContainsKey(reviewId)
                  && reviews.ListForProviderAsync(provider, 0, 10, ct).Result.Total == 0 && alerts.Reported.Contains((customer, ReportAlert.ReviewHidden)));

        var noAction = Queue().DecideAsync(trust.Reports.First(r => r.Status == ReportStatus.Open && r.Reason == ReportReason.Late).Id,
            new ReportDecision(ReportOutcome.NoAction, "Ten minutes late, within reason."), ct).Result;
        check("admin reports: no action tells the reporter nothing was broken this time",
            () => noAction.IsSuccess && alerts.Reported.Contains((customer, ReportAlert.NoAction)));

        var suspended = Queue().DecideAsync(unsafeReport.Value!.Id, new ReportDecision(ReportOutcome.Suspended, "Drunk at a customer's home."), ct).Result;
        check("admin reports: suspending the reported provider ends their sessions and hides them from search",
            () => suspended.IsSuccess && providerUser.Status == UserStatus.Suspended
                  && m.Providers.All.Single(p => p.Id == provider).Status == ProviderStatus.Suspended && suspended.Value!.ReportedStatus == "suspended");
        check("photos: a suspended provider cannot add photos",
            () => Photos(provider).AddAsync(PhotoKind.Work, jpeg, null, ct).Result.Failure?.Code == "provider.suspended");

        // ---------- Review moderation ----------
        reviews.All.Add((Guid.NewGuid(), new NewReview(Finished(customer).Id, customer, provider, 4, "Fine job", start.AddDays(3))));
        var plainReview = reviews.All[^1].Id;
        AdminReviewHandler Moderation(bool mfa = true) =>
            new(new TestUser(admin, [Roles.Admin], mfa ? [AuthMethods.Password, AuthMethods.Mfa] : [AuthMethods.Password]), trust, alerts, m, m, clock);

        check("admin reviews: an admin without a second factor is refused",
            () => Moderation(mfa: false).ListAsync(ReviewFilter.All, null, null, null, ct).Result.Failure?.Code == "auth.admin_mfa_required");
        check("admin reviews: the hidden filter lists the review hidden above, with its reason",
            () => Moderation().ListAsync(ReviewFilter.Hidden, null, 1, 25, ct).Result.Value!.Items.Single().HiddenReason == "Insults and a phone number.");
        check("admin reviews: hiding needs a reason",
            () => Moderation().HideAsync(plainReview, new HideReviewRequest("x"), ct).Result.Failure?.Code == "review.hide_reason");
        var hiddenPlain = Moderation().HideAsync(plainReview, new HideReviewRequest("Wrong booking"), ct).Result;
        check("admin reviews: a hidden review keeps its reason and leaves the provider page",
            () => hiddenPlain.IsSuccess && hiddenPlain.Value!.Hidden && hiddenPlain.Value.HiddenReason == "Wrong booking"
                  && reviews.ListForProviderAsync(provider, 0, 10, ct).Result.Total == 0);
        var shown = Moderation().ShowAsync(plainReview, ct).Result;
        check("admin reviews: showing it again clears the reason and it is back on the page",
            () => shown.IsSuccess && !shown.Value!.Hidden && shown.Value.HiddenReason is null && reviews.ListForProviderAsync(provider, 0, 10, ct).Result.Total == 1);
        check("admin reviews: searching by provider name finds its reviews",
            () => Moderation().ListAsync(ReviewFilter.All, "dara cool", 1, 25, ct).Result.Value!.Total == 2);
    }

    private static PhoneNumber Phone(string raw) => PhoneNumber.TryParse(raw, out var phone) ? phone : throw new ArgumentException(raw);

    private static bool Throws<T>(Action action, string code)
        where T : Exception
    {
        try
        {
            action();
            return false;
        }
        catch (T ex)
        {
            return ex is DomainException d && d.Code == code;
        }
    }
}

/// <summary>Reviews that the trust store can hide, shared by the self-check and the harness review stores.</summary>
internal interface IMemReviewBook
{
    List<(Guid Id, NewReview Review)> All { get; }

    Dictionary<Guid, (string Reason, Guid? By, DateTimeOffset At)> Hidden { get; }

    /// <summary>Recomputes the provider's rating without hidden reviews (the database trigger's job).</summary>
    void Refresh(Guid providerId);
}

/// <summary>The trust tables in memory, with the database's rules: one profile photo, 8 work photos, one open report per booking.</summary>
internal sealed class MemTrustStore(MemMarket market, MemUsers users, IMemReviewBook reviews) : ITrustStore
{
    public List<ProviderPhoto> Photos { get; } = [];

    public List<MemReport> Reports { get; } = [];

    public Task<IReadOnlyList<ProviderPhoto>> ListPhotosAsync(IReadOnlyCollection<Guid> providerIds, PhotoKind? kind, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ProviderPhoto>>(Photos.Where(p => providerIds.Contains(p.ProviderId) && (kind is null || p.Kind == kind)).OrderBy(p => p.CreatedAt).ToList());

    public Task<ProviderPhoto?> FindPhotoAsync(Guid photoId, CancellationToken cancellationToken) => Task.FromResult(Photos.FirstOrDefault(p => p.Id == photoId));

    public Task<string?> AddPhotoAsync(ProviderPhoto photo, CancellationToken cancellationToken)
    {
        string? old = null;
        if (photo.Kind == PhotoKind.Profile)
        {
            var existing = Photos.FirstOrDefault(p => p.ProviderId == photo.ProviderId && p.Kind == PhotoKind.Profile);
            if (existing is not null)
            {
                old = existing.FileKey;
                Photos.Remove(existing);
            }
        }
        else if (Photos.Count(p => p.ProviderId == photo.ProviderId && p.Kind == PhotoKind.Work) >= 8)
        {
            throw new DomainException("data.rule", "The change breaks a data rule.");
        }

        Photos.Add(photo with { Caption = photo.Kind == PhotoKind.Profile ? null : photo.Caption });
        return Task.FromResult(old);
    }

    public Task DeletePhotoAsync(Guid photoId, CancellationToken cancellationToken)
    {
        Photos.RemoveAll(p => p.Id == photoId);
        return Task.CompletedTask;
    }

    public Task<Guid?> AddReportAsync(NewReport report, CancellationToken cancellationToken)
    {
        if (Reports.Any(r => r.Status == ReportStatus.Open && r.ReporterId == report.ReporterId && r.BookingId == report.BookingId && r.ReviewId == report.ReviewId))
        {
            return Task.FromResult<Guid?>(null);
        }

        var id = Guid.NewGuid();
        Reports.Add(new MemReport
        {
            Id = id, ReporterId = report.ReporterId, ReportedUserId = report.ReportedUserId, BookingId = report.BookingId,
            ReviewId = report.ReviewId, Reason = report.Reason, Details = report.Details, CreatedAt = report.CreatedAt,
        });
        return Task.FromResult<Guid?>(id);
    }

    public Task<int> CountReportsSinceAsync(Guid reporterId, DateTimeOffset since, CancellationToken cancellationToken) =>
        Task.FromResult(Reports.Count(r => r.ReporterId == reporterId && r.CreatedAt >= since));

    public Task<IReadOnlyList<MyReportView>> ListMyReportsAsync(Guid reporterId, int take, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<MyReportView>>(Reports.Where(r => r.ReporterId == reporterId)
            .OrderByDescending(r => r.CreatedAt).ThenBy(r => r.Id).Take(take)
            .Select(r => new MyReportView(r.Id, r.BookingId, Code(r.BookingId), r.ReviewId, r.Reason, r.Status, r.CreatedAt, r.DecidedAt)).ToList());

    public Task<(IReadOnlyList<AdminReportRecord> Items, int Total)> ListReportsAsync(AdminReportQuery query, CancellationToken cancellationToken)
    {
        var all = Reports.Select(Record)
            .Where(r => query.Status is null || r.Status == query.Status)
            .Where(r => query.Search is null || Matches(query.Search, r.BookingCode, r.ReporterName, r.ReportedName))
            .OrderByDescending(r => r.Status == ReportStatus.Open)
            .ThenByDescending(r => r.Status == ReportStatus.Open && r.Reason == ReportReason.Unsafe)
            .ThenBy(r => r.Status == ReportStatus.Open ? r.CreatedAt : DateTimeOffset.MaxValue)
            .ThenByDescending(r => r.DecidedAt)
            .ToList();
        return Task.FromResult<(IReadOnlyList<AdminReportRecord>, int)>((all.Skip(query.Skip).Take(query.Take).ToList(), all.Count));
    }

    public Task<AdminReportRecord?> FindReportAsync(Guid reportId, CancellationToken cancellationToken) =>
        Task.FromResult(Reports.Where(r => r.Id == reportId).Select(Record).FirstOrDefault());

    public Task<bool> CloseReportAsync(Guid reportId, ReportOutcome outcome, string note, Guid adminId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var report = Reports.FirstOrDefault(r => r.Id == reportId && r.Status == ReportStatus.Open);
        if (report is null)
        {
            return Task.FromResult(false);
        }

        report.Status = ReportStatus.Closed;
        report.Outcome = outcome;
        report.Note = note;
        report.DecidedAt = now;
        return Task.FromResult(true);
    }

    public Task<int> CountOpenReportsAsync(CancellationToken cancellationToken) => Task.FromResult(Reports.Count(r => r.Status == ReportStatus.Open));

    public Task<(IReadOnlyList<AdminReviewRecord> Items, int Total)> ListReviewsAsync(AdminReviewQuery query, CancellationToken cancellationToken)
    {
        var all = reviews.All.Select(r => Review(r.Id, r.Review))
            .Where(r => query.Filter switch
            {
                ReviewFilter.Visible => !r.Hidden,
                ReviewFilter.Hidden => r.Hidden,
                ReviewFilter.Reported => r.OpenReports > 0,
                _ => true,
            })
            .Where(r => query.Search is null || Matches(query.Search, r.BookingCode, r.AuthorName, r.ProviderName, r.Comment))
            .OrderByDescending(r => r.CreatedAt)
            .ToList();
        return Task.FromResult<(IReadOnlyList<AdminReviewRecord>, int)>((all.Skip(query.Skip).Take(query.Take).ToList(), all.Count));
    }

    public Task<AdminReviewRecord?> FindReviewAsync(Guid reviewId, CancellationToken cancellationToken) =>
        Task.FromResult(reviews.All.Where(r => r.Id == reviewId).Select(r => Review(r.Id, r.Review)).FirstOrDefault());

    public Task SetReviewHiddenAsync(Guid reviewId, string? reason, Guid adminId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (reason is null)
        {
            reviews.Hidden.Remove(reviewId);
        }
        else
        {
            reviews.Hidden[reviewId] = (reason, adminId, now);
        }

        var review = reviews.All.FirstOrDefault(r => r.Id == reviewId);
        if (review.Review is not null)
        {
            reviews.Refresh(review.Review.ProviderId);
        }

        return Task.CompletedTask;
    }

    private AdminReportRecord Record(MemReport r)
    {
        var booking = market.Bookings.FirstOrDefault(b => b.Id == r.BookingId);
        var review = reviews.All.FirstOrDefault(x => x.Id == r.ReviewId);
        var reported = users.All.FirstOrDefault(u => u.Id == r.ReportedUserId);
        return new AdminReportRecord(
            r.Id, r.Reason, r.Details, r.Status, r.Outcome, r.Note, r.CreatedAt, r.DecidedAt, r.BookingId, Code(r.BookingId),
            r.ReporterId, Name(r.ReporterId, booking), booking?.ProviderId == r.ReporterId,
            r.ReportedUserId, Name(r.ReportedUserId, booking), (reported?.Status ?? UserStatus.Active).ToString().ToLowerInvariant(),
            r.ReviewId, review.Review?.Rating, review.Review?.Comment, r.ReviewId is { } id ? reviews.Hidden.ContainsKey(id) : null,
            Reports.Count(o => o.ReportedUserId == r.ReportedUserId && o.Id != r.Id),
            Reports.Count(o => o.ReportedUserId == r.ReportedUserId && o.Outcome is ReportOutcome.Warned or ReportOutcome.Suspended or ReportOutcome.ReviewHidden));
    }

    private AdminReviewRecord Review(Guid id, NewReview r)
    {
        var hidden = reviews.Hidden.TryGetValue(id, out var h);
        return new AdminReviewRecord(id, r.Rating, r.Comment, r.CreatedAt, r.CustomerId, users.All.FirstOrDefault(u => u.Id == r.CustomerId)?.DisplayName ?? "Customer",
            r.ProviderId, market.Providers.All.FirstOrDefault(p => p.Id == r.ProviderId)?.BusinessName ?? "Provider", r.BookingId, Code(r.BookingId),
            hidden, hidden ? h.Reason : null, hidden ? h.At : null, Reports.Count(o => o.ReviewId == id && o.Status == ReportStatus.Open));
    }

    private string Code(Guid bookingId) => market.Bookings.FirstOrDefault(b => b.Id == bookingId)?.Code ?? "CC-0";

    /// <summary>A provider is named by their business on their own bookings, everyone else by their display name.</summary>
    private string Name(Guid userId, Booking? booking) =>
        booking?.ProviderId == userId && market.Providers.All.FirstOrDefault(p => p.Id == userId) is { } p
            ? p.BusinessName
            : users.All.FirstOrDefault(u => u.Id == userId)?.DisplayName ?? "User";

    private static bool Matches(string search, params string?[] fields) =>
        fields.Any(f => f is not null && f.Contains(search, StringComparison.OrdinalIgnoreCase));
}

internal sealed class MemReport
{
    public Guid Id { get; set; }

    public Guid ReporterId { get; set; }

    public Guid ReportedUserId { get; set; }

    public Guid BookingId { get; set; }

    public Guid? ReviewId { get; set; }

    public ReportReason Reason { get; set; }

    public string? Details { get; set; }

    public ReportStatus Status { get; set; } = ReportStatus.Open;

    public ReportOutcome? Outcome { get; set; }

    public string? Note { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? DecidedAt { get; set; }
}

/// <summary>Just enough of the admin queries for suspending someone: their row after the change.</summary>
internal sealed class StubAdminQueries(MemUsers users) : IAdminQueries
{
    public Task<(IReadOnlyList<AdminBookingRow> Items, int Total)> BookingsAsync(AdminBookingQuery query, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<(IReadOnlyList<AdminPaymentRow> Items, int Total)> PaymentsAsync(AdminPaymentQuery query, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<(IReadOnlyList<AdminUserRow> Items, int Total)> UsersAsync(AdminUserQuery query, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IReadOnlyDictionary<BookingStatus, int>> BookingCountsAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IReadOnlyList<BookingFact>> BookingsCreatedSinceAsync(DateTimeOffset since, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IReadOnlyList<PaymentFact>> PaymentsPaidSinceAsync(DateTimeOffset since, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<UserCounts> UserCountsAsync(DateTimeOffset newSince, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<AdminUserRow?> UserAsync(Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult(users.All.Where(u => u.Id == userId)
            .Select(u => new AdminUserRow(u.Id, u.DisplayName, u.Phone, u.Email, [], u.Status, null, null, u.CreatedAt)).FirstOrDefault());
}
