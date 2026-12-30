// Step 1 (alerts): the reply window, the alert texts, the inbox, and Telegram linking and delivery,
// run through the real handlers with in-memory stand-ins.
using CamCare.Application.Abstractions;
using CamCare.Application.Features.Alerts;
using CamCare.Application.Features.Bookings;
using CamCare.Domain;
using CamCare.Domain.Auth;
using CamCare.Domain.Bookings;
using CamCare.Domain.Common;
using CamCare.Domain.Scheduling;

internal static class AlertChecks
{
    public static void Run(Action<string, Func<bool>> check, Func<Action, string, bool> throws, DateTimeOffset now)
    {
        _ = throws;
        var ct = CancellationToken.None;
        DateTimeOffset At(int day, int hour, int minute = 0) => CambodiaTime.At(new DateOnly(2026, 12, day), new TimeOnly(hour, minute));

        // ---- The reply window ----
        check("the database cut-off is the reply window the other way round, at every minute of three days", () =>
            new[] { ResponseDeadline.Window, ResponseDeadline.QuoteWindow, TimeSpan.FromHours(20) }.All(window =>
                Enumerable.Range(0, 3 * 24 * 4 + 1).Select(i => At(10, 0).AddMinutes(15 * i)).All(moment =>
                {
                    var cut = ResponseDeadline.SentBefore(moment, window);
                    return ResponseDeadline.AddDaytime(cut, window) <= moment && ResponseDeadline.AddDaytime(cut.AddMinutes(1), window) > moment;
                })));

        // ---- The reminder before a job, and errors in Khmer ----
        check("a job at 14:00 is reminded of at 12:00", () => JobReminder.At(At(10, 14)) == At(10, 12));
        check("a job at 08:00 is reminded of at 20:00 the evening before, not at 06:00", () => JobReminder.At(At(10, 8)) == At(9, 20) && JobReminder.At(At(10, 9)) == At(10, 7));
        check("no reminder for someone who has just paid, or once the job time has come", () =>
            JobReminder.IsDue(At(10, 14), At(9, 9), At(10, 12)) && !JobReminder.IsDue(At(10, 14), At(10, 11, 30), At(10, 12)) && !JobReminder.IsDue(At(10, 14), At(9, 9), At(10, 14)));
        check("every Khmer message uses only the parts its English one has, and no message is there twice", () =>
            CamCare.Application.Common.KhmerMessages.All.All(m => Enumerable.Range(0, 5).All(i => !m.Khmer.Contains($"{{{i}}}", StringComparison.Ordinal) || m.English.Contains($"{{{i}}}", StringComparison.Ordinal)))
            && CamCare.Application.Common.KhmerMessages.All.Select(m => m.English).Distinct().Count() == CamCare.Application.Common.KhmerMessages.All.Count);
        check("an error with a booking code is found in Khmer with that code", () =>
            CamCare.Application.Common.KhmerMessages.Find("Booking CC-1042 is waiting for your payment. Pay it or cancel it first.") is { } km && km.Contains("CC-1042", StringComparison.Ordinal) && !km.Contains("Pay", StringComparison.Ordinal)
            && CamCare.Application.Common.KhmerMessages.Find("Something nobody translated.") is null);

        // ---- Paid jobs nobody closed ----
        Booking Job()
        {
            var slot = new CamCare.Domain.Common.TimeRange(At(10, 9), At(10, 11));
            var b = Booking.Request(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), BookingType.FixedPrice, "USD", "[Street]", "Daun Penh", null, "Clean", slot, At(9, 9));
            b.Accept(15m, 12m, At(9, 9));
            b.MarkPaid(true, At(9, 9));
            return b;
        }

        check("a paid job is asked about 24 hours after its start, and only once", () =>
        {
            var b = Job();
            return !b.AskIfDone(At(11, 8, 59)) && !b.IsAsked && b.AskIfDone(At(11, 9)) && b.IsAsked && !b.AskIfDone(At(12, 9));
        });
        check("a started job counts from its end, or from when it was started if that was later", () =>
        {
            var b = Job();
            b.Start(At(10, 9));
            var late = Job();
            late.Start(At(10, 15));
            return b.LateSince == At(10, 11) && late.LateSince == At(10, 15);
        });
        check("starting the job after all takes the question back", () =>
        {
            var b = Job();
            b.AskIfDone(At(11, 9));
            b.Start(At(11, 10));
            return !b.IsAsked && b.DoneAskedAt is null;
        });
        check("yes, it's done: every step is walked, then the customer confirms", () =>
        {
            var b = Job();
            b.AskIfDone(At(11, 9));
            var steps = 0;
            while (b.CatchUp(At(11, 10))) { steps++; }
            b.Confirm(At(11, 10));
            return steps == 2 && b.Status == BookingStatus.Completed;
        });
        // Job() is paid well before, and is at 10 December, 9:00 to 10:00 or as the other checks above use it.
        check("coming: asked from the reminder, missed an hour before, late 15 minutes after, 'nobody came' 30 minutes after", () =>
        {
            var b = Job();
            var start = b.ScheduledStart!.Value;
            return b.ConfirmFrom == JobReminder.At(start) && b.UnconfirmedFrom == start.AddHours(-1) && b.LateFrom == start.AddMinutes(15) && b.NobodyCameFrom == start.AddMinutes(30);
        });
        check("coming: once said, nothing is missed; saying it twice keeps the first time", () =>
        {
            var b = Job();
            var at = b.ConfirmFrom!.Value;
            b.ConfirmComing(at);
            b.ConfirmComing(at.AddMinutes(5));
            return b.ProviderConfirmedAt == at && b.ConfirmFrom is null && b.UnconfirmedFrom is null && b.NobodyCameFrom is not null;
        });
        check("coming: not days before, and not once the job is started", () =>
        {
            var early = Job();
            var started = Job();
            started.Start(started.ScheduledStart!.Value);
            return Code(() => early.ConfirmComing(early.ConfirmFrom!.Value.AddMinutes(-1))) == "booking.confirm_too_early"
                && Code(() => started.ConfirmComing(started.ScheduledStart!.Value)) == "booking.not_paid_job" && started.NobodyCameFrom is null && started.LateFrom is null;
        });
        check("nobody came: not before 30 minutes, then the money waits", () =>
        {
            var b = Job();
            var from = b.NobodyCameFrom!.Value;
            var refused = Code(() => b.ReportNobodyCame(from.AddMinutes(-1)));
            b.ReportNobodyCame(from);
            return refused == "booking.nobody_came_early" && b.Status == BookingStatus.Disputed && b.NobodyCameFrom is null;
        });
        string? Code(Action act)
        {
            try { act(); return null; }
            catch (CamCare.Domain.Common.DomainException ex) { return ex.Code; }
        }

        check("a request at 09:00 must be answered by 11:00", () => ResponseDeadline.For(At(7, 9), null, ResponseDeadline.Window) == At(7, 11));
        check("the clock stops at 21:00: a request at 20:00 is due at 08:00 next morning", () => ResponseDeadline.For(At(7, 20), null, ResponseDeadline.Window) == At(8, 8));
        check("a request sent at night waits for the morning: 23:00 is due at 09:00", () => ResponseDeadline.For(At(7, 23), null, ResponseDeadline.Window) == At(8, 9));
        check("a request at 05:00 is also due at 09:00", () => ResponseDeadline.For(At(7, 5), null, ResponseDeadline.Window) == At(7, 9));
        check("the answer is due 1 hour before the job when that comes first", () => ResponseDeadline.For(At(7, 8, 30), At(7, 10), ResponseDeadline.Window) == At(7, 9));
        check("the provider always gets at least 15 minutes", () => ResponseDeadline.For(At(7, 8, 30), At(7, 8, 40), ResponseDeadline.Window) == At(7, 8, 45));
        check("a request on a later day keeps the full 2 hours", () => ResponseDeadline.For(At(7, 9), At(9, 9), ResponseDeadline.Window) == At(7, 11));

        check("a price request gets 6 hours of daytime: 18:00 is due at 10:00 next morning", () => ResponseDeadline.For(At(7, 18), null, ResponseDeadline.QuoteWindow) == At(8, 10));

        var customer = Guid.NewGuid();
        var provider = Guid.NewGuid();
        var service = Guid.NewGuid();
        Booking Request(DateTimeOffset at, TimeRange? slot = null) =>
            Booking.Request(customer, provider, service, BookingType.QuoteBased, "USD", "[Street 1, house 2]", "Daun Penh", null, "AC leaks", slot, at);

        check("a new request shows when it must be answered, an accepted one does not", () =>
        {
            var b = Request(At(7, 9));
            var due = b.RespondBy;
            b.Accept(At(7, 9, 30));
            return due == At(7, 15) && b.RespondBy is null;
        });
        check("a price request at 20:30 is still open at 22:30 and expires at 12:30 next day", () =>
        {
            var b = Request(At(7, 20, 30));
            return !b.ApplyTimeout(At(7, 22, 30)) && !b.ApplyTimeout(At(8, 12, 29)) && b.ApplyTimeout(At(8, 12, 30)) && b.Status == BookingStatus.Expired;
        });
        check("the booking view carries the answer-by time", () =>
        {
            var b = Request(At(7, 9));
            return CamCare.Application.Features.Marketplace.BookingView.For(b, customer).RespondBy == At(7, 15);
        });

        // ---- Alert texts ----
        var context = new AlertContext("AC cleaning", "Sokha Cool Service", "Daun Penh", At(8, 9), At(7, 11), "$25.00", true);
        check("a new time for the same price is named in the title", () => AlertTexts.ForBooking(BookingAlert.NewTime, "en", context with { NewStart = At(8, 10) }) is var (title, body)
            && title.StartsWith("New time: Tue 8 Dec, 10:00", StringComparison.Ordinal) && body!.Contains("The price is the same: $25.00", StringComparison.Ordinal));
        check("a price for another time names the time too", () => AlertTexts.ForBooking(BookingAlert.QuotationSent, "en", context with { NewStart = At(8, 10) }).Body!.StartsWith("New time: Tue 8 Dec, 10:00", StringComparison.Ordinal)
            && !AlertTexts.ForBooking(BookingAlert.QuotationSent, "en", context).Body!.Contains("New time", StringComparison.Ordinal));
        var all = Enum.GetValues<BookingAlert>();
        check("every alert has a short title and a body in English and Khmer", () => all.All(a =>
        {
            var (en, enBody) = AlertTexts.ForBooking(a, "en", context);
            var (km, kmBody) = AlertTexts.ForBooking(a, "km", context);
            return en.Length is > 0 and <= 150 && km.Length is > 0 and <= 150 && en != km
                && !string.IsNullOrWhiteSpace(enBody) && !string.IsNullOrWhiteSpace(kmBody)
                && !(en + enBody + km + kmBody).Contains('{', StringComparison.Ordinal);
        }));
        check("a new-request alert names the service, district and time, and when to answer", () =>
        {
            var (title, body) = AlertTexts.ForBooking(BookingAlert.Requested, "en", context);
            return title == "New request: AC cleaning" && body == "Daun Penh, Tue 8 Dec, 9:00 AM. Accept by Mon 7 Dec, 11:00 AM, or it expires.";
        });
        check("a price request asks for a price instead", () =>
        {
            var (title, body) = AlertTexts.ForBooking(BookingAlert.Requested, "en", context with { FixedPrice = false });
            return title == "Price asked: AC cleaning" && body == "Daun Penh, Tue 8 Dec, 9:00 AM. Send a price by Mon 7 Dec, 11:00 AM, or the request expires.";
        });
        check("Khmer alerts write the time as day/month and hour", () => AlertTexts.Time(At(8, 9), khmer: true) == "08/12 ម៉ោង 9:00 AM");
        check("each kind of booking alert goes to the right side", () =>
        {
            var b = Request(At(7, 9));
            return AlertService.Recipients(b, BookingAlert.Requested).SequenceEqual([provider])
                && AlertService.Recipients(b, BookingAlert.Accepted).SequenceEqual([customer])
                && AlertService.Recipients(b, BookingAlert.Paid).SequenceEqual([provider])
                && AlertService.Recipients(b, BookingAlert.Done).SequenceEqual([customer])
                && AlertService.Recipients(b, BookingAlert.DisputeDecided).Count() == 2;
        });

        // ---- The alert service and the inbox ----
        var clock = new MarketClock(now);
        var store = new MemNotificationStore();
        var users = new MemUsers();
        var english = User.RegisterCustomer("en@camcare.test", "x", "Dara", Phone("+85512000001"), "en", now);
        var khmer = User.RegisterCustomer("km@camcare.test", "x", "Srey", Phone("+85512000002"), "km", now);
        users.All.AddRange([english, khmer]);
        var problems = new ListAlertProblems();
        var labels = new FixedLabels("AC cleaning", "Sokha Cool Service");
        var alerts = new AlertService(store, users, labels, problems, clock);

        var booking = Booking.Request(khmer.Id, english.Id, service, BookingType.QuoteBased, "USD", "[Street 1, house 2]", "Daun Penh", null, "AC leaks",
            new TimeRange(now.AddDays(1), now.AddDays(1).AddHours(1)), now);
        alerts.BookingAsync(booking, BookingAlert.Requested, ct).Wait();
        check("a new request alerts the provider, in their language", () =>
            store.Rows.Count == 1 && store.Rows[0].UserId == english.Id && store.Rows[0].Kind == "booking_requested" && store.Rows[0].Title == "Price asked: AC cleaning");
        check("alerts never carry the customer's address", () => store.Rows.All(r => !(r.Title + r.Body).Contains("Street", StringComparison.Ordinal)));

        alerts.BookingAsync(booking, BookingAlert.Accepted, ct).Wait();
        check("the customer is alerted in Khmer", () => store.Rows.Last().UserId == khmer.Id && store.Rows.Last().Title.StartsWith("បានទទួលយក", StringComparison.Ordinal));

        alerts.BookingAsync(booking, BookingAlert.Reminder, ct).Wait();
        alerts.BookingAsync(booking, BookingAlert.Reminder, ct).Wait();
        check("the 30-minute reminder goes out once", () => store.Rows.Count(r => r.Kind == "request_reminder") == 1);

        alerts.BookingAsync(booking, BookingAlert.DisputeDecided, ct).Wait();
        check("a decided problem alerts both sides", () => store.Rows.Count(r => r.Kind == "dispute_decided") == 2);

        var chat = Guid.NewGuid();
        alerts.MessageAsync(english.Id, khmer.Id, chat, booking.Id, ct).Wait();
        alerts.MessageAsync(english.Id, khmer.Id, chat, booking.Id, ct).Wait();
        check("several messages in a row give one alert, without the message text", () =>
            store.Rows.Count(r => r.Kind == "message") == 1 && store.Rows.Last().Title == "New message from Srey");
        clock.Advance(TimeSpan.FromMinutes(16));
        alerts.MessageAsync(english.Id, khmer.Id, chat, booking.Id, ct).Wait();
        check("after 15 quiet minutes a new message alerts again", () => store.Rows.Count(r => r.Kind == "message") == 2);

        alerts.PayoutAsync(english.Id, 69.6m, "USD", "ABA-123", ct).Wait();
        check("a payout alert shows the amount and the reference", () => store.Rows.Last().Title == "Payout sent: $69.60" && store.Rows.Last().Body!.Contains("ABA-123", StringComparison.Ordinal));

        var broken = new AlertService(new BrokenStore(), users, labels, problems, clock);
        check("an alert that cannot be written is logged and never fails the action", () =>
        {
            broken.BookingAsync(booking, BookingAlert.Requested, ct).Wait();
            return problems.Count == 1;
        });

        var inbox = new NotificationInboxHandler(new TestUser(english.Id, [Roles.Provider]), store, clock);
        var page = inbox.ListAsync(1, 20, ct).Result.Value!;
        check("the inbox lists a person's alerts newest first, with the unread count", () =>
            page.Items.Count == page.Total && page.Unread == page.Total && page.Items[0].Kind == "payout_sent"
            && page.Items.All(i => store.Rows.Single(r => r.Id == i.Id).UserId == english.Id));
        check("opening one alert marks only that one read", () =>
            inbox.MarkReadAsync(page.Items[0].Id, ct).Result.Value!.Unread == page.Total - 1);
        check("someone else's alert cannot be marked read", () =>
        {
            var theirs = store.Rows.First(r => r.UserId == khmer.Id).Id;
            inbox.MarkReadAsync(theirs, ct).Wait();
            return store.Rows.Single(r => r.Id == theirs).ReadAt is null;
        });
        check("mark all as read clears the count", () => inbox.MarkReadAsync(null, ct).Result.Value!.Unread == 0);
        check("signed-out callers get no inbox", () => new NotificationInboxHandler(new TestUser(null), store, clock).ListAsync(1, 20, ct).Result.Failure is not null);

        // ---- Telegram: linking ----
        var telegram = new FakeTelegram();
        var on = new TelegramSettings("123456:ABCDEFGHIJKLMNOPQRSTUVWXYZabcdef1234", "camcare_test_bot");
        var random = new CamCare.Infrastructure.Security.SecureRandom();
        TelegramLinkHandler Link(Guid id, TelegramSettings? settings = null) => new(new TestUser(id, [Roles.Customer]), store, random, settings ?? on, clock);
        var bot = new TelegramBotHandler(store, users, telegram, clock);

        check("without a bot the app says Telegram is not available", () =>
            !Link(khmer.Id, new TelegramSettings(null, null)).GetAsync(ct).Result.Value!.Available
            && Link(khmer.Id, new TelegramSettings(null, null)).CreateLinkAsync(ct).Result.Failure?.Code == "telegram.off");
        var link = Link(khmer.Id).CreateLinkAsync(ct).Result.Value!;
        var code = link.Url[(link.Url.IndexOf("start=", StringComparison.Ordinal) + 6)..];
        check("the link opens the bot with a one-time code that works for 10 minutes", () =>
            link.Url.StartsWith("https://t.me/camcare_test_bot?start=", StringComparison.Ordinal) && code.Length >= 40
            && link.ExpiresAt == clock.UtcNow + TimeSpan.FromMinutes(10) && !store.CodeHashes.Contains(code));

        const long khmerChat = 5001;
        bot.HandleAsync(new TelegramUpdate(1, khmerChat, "/start " + code), ct).Wait();
        check("opening the link connects the chat and says so in the person's language", () =>
            store.LinkOf(khmer.Id) == khmerChat && telegram.Last(khmerChat) == TelegramBotHandler.Linked("km")
            && Link(khmer.Id).GetAsync(ct).Result.Value!.Linked);
        bot.HandleAsync(new TelegramUpdate(2, 5002, "/start " + code), ct).Wait();
        check("a used code does not work again, from any chat", () => telegram.Last(5002) == TelegramBotHandler.BadCode && store.LinkOf(khmer.Id) == khmerChat);

        var late = Link(english.Id).CreateLinkAsync(ct).Result.Value!;
        clock.Advance(TimeSpan.FromMinutes(11));
        bot.HandleAsync(new TelegramUpdate(3, 6001, "/start " + late.Url[(late.Url.IndexOf("start=", StringComparison.Ordinal) + 6)..]), ct).Wait();
        check("an expired code does not work", () => telegram.Last(6001) == TelegramBotHandler.BadCode && store.LinkOf(english.Id) is null);
        bot.HandleAsync(new TelegramUpdate(4, 6001, "/start"), ct).Wait();
        check("opening the bot without a link explains how to connect", () => telegram.Last(6001) == TelegramBotHandler.Welcome);
        bot.HandleAsync(new TelegramUpdate(5, khmerChat, "hello?"), ct).Wait();
        check("other messages are told the bot only sends alerts", () => telegram.Last(khmerChat) == TelegramBotHandler.OnlyAlerts);

        // ---- Telegram: delivery ----
        var delivery = new TelegramDeliveryHandler(store, telegram, clock);
        check("alerts from before the link are not sent to Telegram", () => delivery.HandleAsync(ct).Result == 0);
        alerts.BookingAsync(booking, BookingAlert.QuotationSent, ct, 40m).Wait();
        alerts.BookingAsync(booking, BookingAlert.Started, ct).Wait();
        check("new alerts go to the linked chat, title then text", () =>
            delivery.HandleAsync(ct).Result == 2 && telegram.SentTo(khmerChat).Count(t => t.EndsWith("CamCare", StringComparison.Ordinal)) == 2
            && telegram.SentTo(khmerChat)[^2].StartsWith("តម្លៃសម្រាប់អ្នក៖ $40.00\n", StringComparison.Ordinal));
        check("each alert is sent once", () => delivery.HandleAsync(ct).Result == 0);

        telegram.FailNext = 1;
        alerts.BookingAsync(booking, BookingAlert.Done, ct).Wait();
        check("when Telegram is down the alert waits and is sent next round", () =>
            delivery.HandleAsync(ct).Result == 0 && delivery.HandleAsync(ct).Result == 1);

        alerts.BookingAsync(booking, BookingAlert.RefundSent, ct, 5m).Wait();
        clock.Advance(TimeSpan.FromHours(7));
        check("an alert older than 6 hours stays in the app only", () => delivery.HandleAsync(ct).Result == 0);

        telegram.Blocked.Add(khmerChat);
        alerts.BookingAsync(booking, BookingAlert.Accepted, ct).Wait();
        check("when someone blocks the bot their chat is unlinked", () => delivery.HandleAsync(ct).Result == 0 && store.LinkOf(khmer.Id) is null);
        telegram.Blocked.Clear();
        clock.Advance(TimeSpan.FromMinutes(1));

        var again = Link(khmer.Id).CreateLinkAsync(ct).Result.Value!;
        bot.HandleAsync(new TelegramUpdate(6, khmerChat, "/start " + again.Url[(again.Url.IndexOf("start=", StringComparison.Ordinal) + 6)..]), ct).Wait();
        bot.HandleAsync(new TelegramUpdate(7, khmerChat, "/stop"), ct).Wait();
        check("/stop turns Telegram alerts off", () => store.LinkOf(khmer.Id) is null && telegram.Last(khmerChat) == TelegramBotHandler.Stopped);

        var mine = Link(english.Id).CreateLinkAsync(ct).Result.Value!;
        var theirsCode = Link(khmer.Id).CreateLinkAsync(ct).Result.Value!;
        bot.HandleAsync(new TelegramUpdate(8, 7001, "/start " + mine.Url[(mine.Url.IndexOf("start=", StringComparison.Ordinal) + 6)..]), ct).Wait();
        bot.HandleAsync(new TelegramUpdate(9, 7001, "/start " + theirsCode.Url[(theirsCode.Url.IndexOf("start=", StringComparison.Ordinal) + 6)..]), ct).Wait();
        check("one chat belongs to one person: linking it again moves it", () => store.LinkOf(english.Id) is null && store.LinkOf(khmer.Id) == 7001);
        check("unlinking from the app works", () => !Link(khmer.Id).UnlinkAsync(ct).Result.Value!.Linked && store.LinkOf(khmer.Id) is null);

        clock.Advance(TimeSpan.FromMinutes(1));
        var relink = Link(khmer.Id).CreateLinkAsync(ct).Result.Value!;
        bot.HandleAsync(new TelegramUpdate(10, 7001, "/start " + relink.Url[(relink.Url.IndexOf("start=", StringComparison.Ordinal) + 6)..]), ct).Wait();
        telegram.RejectNext = 1;
        alerts.BookingAsync(booking, BookingAlert.Accepted, ct).Wait();
        alerts.BookingAsync(booking, BookingAlert.Done, ct).Wait();
        check("a message Telegram refuses is skipped, not retried forever", () => delivery.HandleAsync(ct).Result == 1 && delivery.HandleAsync(ct).Result == 0);
    }

    private static PhoneNumber Phone(string raw) => PhoneNumber.TryParse(raw, out var phone) ? phone : throw new InvalidOperationException(raw);
}

internal sealed class FixedLabels(string service, string other) : IBookingLabelSource
{
    public Task<IReadOnlyDictionary<Guid, BookingLabel>> GetAsync(IReadOnlyCollection<Guid> bookingIds, Guid viewerId, string language, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<Guid, BookingLabel>>(bookingIds.ToDictionary(id => id, _ => new BookingLabel(service, other)));
}

internal sealed class ListAlertProblems : IAlertProblems
{
    public int Count { get; private set; }

    public void Report(string what, Exception exception) => Count++;
}

/// <summary>Counts the alerts the booking steps raise, for the marketplace checks.</summary>
internal sealed class RecordingAlerts : IAlerts
{
    public List<(Guid BookingId, BookingAlert Alert)> Booked { get; } = [];
    public List<DateTimeOffset?> NewStarts { get; } = [];
    public List<Guid> Messaged { get; } = [];

    public Task BookingAsync(Booking booking, BookingAlert alert, CancellationToken cancellationToken, decimal? amount = null, DateTimeOffset? newStart = null)
    {
        Booked.Add((booking.Id, alert));
        NewStarts.Add(newStart);
        return Task.CompletedTask;
    }

    public Task MessageAsync(Guid recipientId, Guid senderId, Guid conversationId, Guid? bookingId, CancellationToken cancellationToken)
    {
        Messaged.Add(recipientId);
        return Task.CompletedTask;
    }

    public Task PayoutAsync(Guid providerId, decimal amount, string currency, string reference, CancellationToken cancellationToken) => Task.CompletedTask;

    public List<(Guid UserId, ReportAlert Alert)> Reported { get; } = [];

    public Task ReportAsync(Guid userId, ReportAlert alert, string bookingCode, Guid bookingId, CancellationToken cancellationToken)
    {
        Reported.Add((userId, alert));
        return Task.CompletedTask;
    }

    public List<(Guid ProviderId, bool Paused)> Records { get; } = [];

    public Task ProviderRecordAsync(Guid providerId, bool paused, CancellationToken cancellationToken)
    {
        Records.Add((providerId, paused));
        return Task.CompletedTask;
    }
}

internal sealed class BrokenStore : INotificationStore
{
    public Task AddAsync(NewNotification notification, CancellationToken cancellationToken) => throw new InvalidOperationException("database down");
    public Task<bool> ExistsAsync(Guid userId, string kind, Guid bookingId, CancellationToken cancellationToken) => throw new InvalidOperationException("database down");
    public Task<bool> RecentUnreadMessageAsync(Guid userId, Guid conversationId, DateTimeOffset since, CancellationToken cancellationToken) => throw new InvalidOperationException("database down");
    public Task<(IReadOnlyList<NotificationRecord> Items, int Total, int Unread)> ListAsync(Guid userId, int skip, int take, CancellationToken cancellationToken) => throw new InvalidOperationException("database down");
    public Task MarkReadAsync(Guid userId, Guid? notificationId, DateTimeOffset now, CancellationToken cancellationToken) => throw new InvalidOperationException("database down");
    public Task<IReadOnlyList<TelegramOutgoing>> ListForTelegramAsync(DateTimeOffset since, int limit, CancellationToken cancellationToken) => throw new InvalidOperationException("database down");
    public Task MarkSentAsync(Guid notificationId, DateTimeOffset now, CancellationToken cancellationToken) => throw new InvalidOperationException("database down");
    public Task SaveLinkCodeAsync(Guid userId, string codeHash, DateTimeOffset expiresAt, CancellationToken cancellationToken) => throw new InvalidOperationException("database down");
    public Task<Guid?> ConsumeLinkCodeAsync(string codeHash, long chatId, DateTimeOffset now, CancellationToken cancellationToken) => throw new InvalidOperationException("database down");
    public Task<DateTimeOffset?> FindLinkAsync(Guid userId, CancellationToken cancellationToken) => throw new InvalidOperationException("database down");
    public Task UnlinkUserAsync(Guid userId, CancellationToken cancellationToken) => throw new InvalidOperationException("database down");
    public Task<Guid?> UnlinkChatAsync(long chatId, CancellationToken cancellationToken) => throw new InvalidOperationException("database down");
}

/// <summary>The inbox and Telegram links in memory, with the same rules as the SQL store.</summary>
internal sealed class MemNotificationStore : INotificationStore
{
    public sealed class Row
    {
        public Guid Id { get; init; } = Guid.NewGuid();
        public Guid UserId { get; init; }
        public string Kind { get; init; } = "";
        public string Title { get; init; } = "";
        public string? Body { get; init; }
        public Guid? BookingId { get; init; }
        public Guid? ConversationId { get; init; }
        public DateTimeOffset CreatedAt { get; init; }
        public DateTimeOffset? ReadAt { get; set; }
        public DateTimeOffset? SentAt { get; set; }
    }

    private readonly object _lock = new();
    private readonly Dictionary<Guid, (long Chat, DateTimeOffset At)> _links = [];
    private readonly Dictionary<string, (Guid User, DateTimeOffset Expires, bool Used)> _codes = [];

    public List<Row> Rows { get; } = [];

    public IReadOnlyCollection<string> CodeHashes { get { lock (_lock) { return _codes.Keys.ToList(); } } }

    public long? LinkOf(Guid userId) { lock (_lock) { return _links.TryGetValue(userId, out var l) ? l.Chat : null; } }

    public Task AddAsync(NewNotification n, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            Rows.Add(new Row { UserId = n.UserId, Kind = n.Kind, Title = n.Title.Length > 150 ? n.Title[..149] + "…" : n.Title, Body = n.Body, BookingId = n.BookingId, ConversationId = n.ConversationId, CreatedAt = n.CreatedAt });
        }

        return Task.CompletedTask;
    }

    public Task<bool> ExistsAsync(Guid userId, string kind, Guid bookingId, CancellationToken cancellationToken)
    {
        lock (_lock) { return Task.FromResult(Rows.Any(r => r.UserId == userId && r.Kind == kind && r.BookingId == bookingId)); }
    }

    public Task<bool> RecentUnreadMessageAsync(Guid userId, Guid conversationId, DateTimeOffset since, CancellationToken cancellationToken)
    {
        lock (_lock) { return Task.FromResult(Rows.Any(r => r.UserId == userId && r.ConversationId == conversationId && r.Kind == "message" && r.ReadAt is null && r.CreatedAt >= since)); }
    }

    public Task<(IReadOnlyList<NotificationRecord> Items, int Total, int Unread)> ListAsync(Guid userId, int skip, int take, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var mine = Rows.Where(r => r.UserId == userId).ToList();
            var items = mine.Select((r, i) => (r, i)).OrderByDescending(x => x.r.CreatedAt).ThenByDescending(x => x.i).Skip(skip).Take(take)
                .Select(x => new NotificationRecord(x.r.Id, x.r.Kind, x.r.Title, x.r.Body, x.r.BookingId, x.r.ConversationId, x.r.CreatedAt, x.r.ReadAt)).ToList();
            return Task.FromResult<(IReadOnlyList<NotificationRecord>, int, int)>((items, mine.Count, mine.Count(r => r.ReadAt is null)));
        }
    }

    public Task MarkReadAsync(Guid userId, Guid? notificationId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            foreach (var r in Rows.Where(r => r.UserId == userId && r.ReadAt is null && (notificationId is null || r.Id == notificationId)))
            {
                r.ReadAt = now;
            }
        }

        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<TelegramOutgoing>> ListForTelegramAsync(DateTimeOffset since, int limit, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            return Task.FromResult<IReadOnlyList<TelegramOutgoing>>(Rows
                .Where(r => r.SentAt is null && r.ReadAt is null && r.CreatedAt >= since && _links.TryGetValue(r.UserId, out var l) && r.CreatedAt >= l.At)
                .Take(limit).Select(r => new TelegramOutgoing(r.Id, _links[r.UserId].Chat, r.Title, r.Body)).ToList());
        }
    }

    public Task MarkSentAsync(Guid notificationId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        lock (_lock) { Rows.Single(r => r.Id == notificationId).SentAt = now; }
        return Task.CompletedTask;
    }

    public Task SaveLinkCodeAsync(Guid userId, string codeHash, DateTimeOffset expiresAt, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            foreach (var key in _codes.Where(c => c.Value.User == userId).Select(c => c.Key).ToList())
            {
                _codes.Remove(key);
            }

            _codes[codeHash] = (userId, expiresAt, false);
        }

        return Task.CompletedTask;
    }

    public Task<Guid?> ConsumeLinkCodeAsync(string codeHash, long chatId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            if (!_codes.TryGetValue(codeHash, out var c) || c.Used || c.Expires <= now)
            {
                return Task.FromResult<Guid?>(null);
            }

            _codes[codeHash] = c with { Used = true };
            foreach (var other in _links.Where(l => l.Value.Chat == chatId && l.Key != c.User).Select(l => l.Key).ToList())
            {
                _links.Remove(other);
            }

            _links[c.User] = (chatId, now);
            return Task.FromResult<Guid?>(c.User);
        }
    }

    public Task<DateTimeOffset?> FindLinkAsync(Guid userId, CancellationToken cancellationToken)
    {
        lock (_lock) { return Task.FromResult<DateTimeOffset?>(_links.TryGetValue(userId, out var l) ? l.At : null); }
    }

    public Task UnlinkUserAsync(Guid userId, CancellationToken cancellationToken)
    {
        lock (_lock) { _links.Remove(userId); }
        return Task.CompletedTask;
    }

    public Task<Guid?> UnlinkChatAsync(long chatId, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var owner = _links.Where(l => l.Value.Chat == chatId).Select(l => (Guid?)l.Key).FirstOrDefault();
            if (owner is { } id)
            {
                _links.Remove(id);
            }

            return Task.FromResult(owner);
        }
    }
}

/// <summary>Telegram in memory: records what the bot sent, and can pretend to be down, blocked or refusing.</summary>
internal sealed class FakeTelegram : ITelegramApi
{
    private readonly object _lock = new();
    private readonly List<(long Chat, string Text)> _sent = [];
    private readonly Queue<TelegramUpdate> _updates = new();

    public HashSet<long> Blocked { get; } = [];
    public int FailNext { get; set; }
    public int RejectNext { get; set; }

    public IReadOnlyList<string> SentTo(long chatId) { lock (_lock) { return _sent.Where(s => s.Chat == chatId).Select(s => s.Text).ToList(); } }

    public string? Last(long chatId) { var sent = SentTo(chatId); return sent.Count == 0 ? null : sent[^1]; }

    public IReadOnlyList<(long Chat, string Text)> All { get { lock (_lock) { return _sent.ToList(); } } }

    public void Queue(TelegramUpdate update) { lock (_lock) { _updates.Enqueue(update); } }

    public Task<IReadOnlyList<TelegramUpdate>> GetUpdatesAsync(long offset, int timeoutSeconds, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var list = _updates.ToList();
            _updates.Clear();
            return Task.FromResult<IReadOnlyList<TelegramUpdate>>(list);
        }
    }

    public Task<TelegramSendResult> SendAsync(long chatId, string text, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            if (FailNext > 0)
            {
                FailNext--;
                return Task.FromResult(TelegramSendResult.Failed);
            }

            if (Blocked.Contains(chatId))
            {
                return Task.FromResult(TelegramSendResult.Blocked);
            }

            if (RejectNext > 0)
            {
                RejectNext--;
                return Task.FromResult(TelegramSendResult.Rejected);
            }

            _sent.Add((chatId, text));
            return Task.FromResult(TelegramSendResult.Sent);
        }
    }
}
