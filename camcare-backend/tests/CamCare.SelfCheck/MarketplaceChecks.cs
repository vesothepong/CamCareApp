// Phase 7: catalog, schedules, availability and the booking lifecycle, run through the real handlers
// with in-memory stand-ins for the database.
using CamCare.Application.Abstractions;
using CamCare.Application.Common;
using CamCare.Application.Features.Bookings;
using CamCare.Application.Features.Marketplace;
using CamCare.Application.Features.Chat;
using CamCare.Application.Payments;
using CamCare.Domain;
using CamCare.Domain.Auth;
using CamCare.Domain.Bookings;
using CamCare.Domain.Catalog;
using CamCare.Domain.Common;
using CamCare.Domain.Payments;
using CamCare.Domain.Providers;
using CamCare.Domain.Quotations;
using CamCare.Domain.Scheduling;

internal static class MarketplaceChecks
{
    public static void Run(Action<string, Func<bool>> check, Func<Action, string, bool> throws, DateTimeOffset start)
    {
        // Monday 7 December 2026, 09:00 in Phnom Penh.
        var clock = new MarketClock(start);
        var m = new MemMarket();
        var ct = CancellationToken.None;
        var admin = Guid.NewGuid();
        var provider = Guid.NewGuid();
        var otherProvider = Guid.NewGuid();
        var customer = Guid.NewGuid();
        var customer2 = Guid.NewGuid();
        var stranger = Guid.NewGuid();

        ICurrentUser Admin(bool mfa = true) => new TestUser(admin, [Roles.Admin], mfa ? [AuthMethods.Password, AuthMethods.Mfa] : [AuthMethods.Password]);
        ICurrentUser Provider(Guid id) => new TestUser(id, [Roles.Provider], [AuthMethods.Otp]);
        ICurrentUser Customer(Guid id) => new TestUser(id, [Roles.Customer], [AuthMethods.Otp]);

        CategoryAdminHandler Categories(ICurrentUser u) => new(u, m, m, m);
        ProviderServicesHandler Services(ICurrentUser u) => new(u, m, m, m);
        ScheduleHandler Schedule(ICurrentUser u) => new(u, m, m.Providers, m, m, clock);
        var noReviews = new MemReviewStore(m);
        DiscoveryHandler Discovery() => new(m, m.Providers, m, m, m, noReviews, new CamCare.Application.Features.Trust.ProviderPhotoLinks(new MemTrustStore(m, new MemUsers(), noReviews), new MemStorage()), clock);
        var alerts = new RecordingAlerts();
        // The chat parts (Phase 8.4 to 8.6) share these stand-ins with the booking steps, so quotation cards land in the same chats.
        var chats = new MemChats(m);
        var pushed = new FakeChatNotifier();
        var files = new MemStorage();
        var attachments = new MemAttachments();
        var views = new MessageViewBuilder(attachments, files, m, m, m, m, m.Extras);
        RequestBookingHandler Request(ICurrentUser u) => new(u, m, m, m, m, m, new BookingChatPoster(chats, pushed, views), m, alerts, clock);
        BookingLifecycleHandler Life(ICurrentUser u) => new(u, m, m, m, m, m, m.Extras, new CamCare.Application.Features.MoneySafety.PartsReceipt(m, m.Extras, new MemProviderChecks(m, new MemMoneyStore(m, new MemPayments(m)), attachments)), m, new BookingChatPoster(chats, pushed, views), m, alerts, clock);

        var tuesday = new DateOnly(2026, 12, 8);
        var monday = new DateOnly(2026, 12, 7);
        TimeRange Local(DateOnly day, int hour, int minute, int minutes) =>
            new(CambodiaTime.At(day, new TimeOnly(hour, minute)), CambodiaTime.At(day, new TimeOnly(hour, minute)).AddMinutes(minutes));

        // ---- Categories (admin) ----
        var acCommand = new CategoryCommand("AC repair", "[km]", "snowflake", BookingType.QuoteBased, 1, 10m, ["national_id"]);
        check("creating a category needs an admin who used a second factor", () =>
            Categories(Admin(mfa: false)).CreateAsync(acCommand, ct).Result.Failure?.Code == "auth.admin_mfa_required");
        var ac = Categories(Admin()).CreateAsync(acCommand, ct).Result.Value!;
        check("an admin with a second factor creates a category", () => ac.IsActive && ac.CommissionOverride == 10m && ac.RequiredDocuments.SequenceEqual(["national_id"]));
        check("a second category with the same name is refused", () =>
            Categories(Admin()).CreateAsync(acCommand with { NameEn = "ac REPAIR" }, ct).Result.Failure?.Kind == ErrorKind.Conflict);
        var cleaning = Categories(Admin()).CreateAsync(new CategoryCommand("Home cleaning", null, null, BookingType.FixedPrice, 4, null, ["national_id"]), ct).Result.Value!;
        check("a provider cannot create categories", () =>
            Categories(Provider(provider)).CreateAsync(acCommand with { NameEn = "Roofing" }, ct).Result.Failure?.Kind == ErrorKind.Forbidden);

        // ---- Providers: one verified for both categories, one still pending ----
        m.AddProvider(provider, "Sokha Cool Air", verified: true, admin, start, ac.Id, cleaning.Id);
        m.AddProvider(otherProvider, "New Pipes Co", verified: false, admin, start, ac.Id);

        // ---- Services (provider) ----
        var cleanCommand = new ServiceCommand(cleaning.Id, "Standard clean", null, "2 rooms", BookingType.FixedPrice, 25m, "USD", 60);
        check("a provider who is not verified cannot list a service", () =>
            Services(Provider(otherProvider)).CreateAsync(cleanCommand with { CategoryId = ac.Id }, ct).Result.Failure?.Code == "provider.not_verified");
        var clean = Services(Provider(provider)).CreateAsync(cleanCommand, ct).Result.Value!;
        check("a verified provider lists a fixed-price service", () => clean.BasePrice == 25m && clean.DurationMinutes == 60 && clean.IsActive);
        var acService = Services(Provider(provider)).CreateAsync(new ServiceCommand(ac.Id, "AC check and quote", null, null, BookingType.QuoteBased, null, "USD", 60), ct).Result.Value!;
        check("a service in a category the provider is not approved for is refused", () =>
        {
            var roofing = Categories(Admin()).CreateAsync(acCommand with { NameEn = "Roofing", SortOrder = 9 }, ct).Result.Value!;
            return Services(Provider(provider)).CreateAsync(cleanCommand with { CategoryId = roofing.Id }, ct).Result.Failure?.Code == "category.not_approved";
        });
        check("a fixed-price service needs a price", () =>
            throws(() => _ = Services(Provider(provider)).CreateAsync(cleanCommand with { BasePrice = null }, ct).GetAwaiter().GetResult(), "service.price"));
        check("a provider cannot edit another provider's service", () =>
            Services(Provider(otherProvider)).UpdateAsync(clean.Id, cleanCommand, ct).Result.Failure?.Kind is ErrorKind.NotFound or ErrorKind.Forbidden);

        // ---- Schedule ----
        var weekdays = new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday };
        var week = weekdays.Select(d => new HoursBlock(d, new TimeOnly(8, 0), new TimeOnly(17, 0))).ToList();
        check("overlapping working hours are refused", () =>
            throws(() => _ = Schedule(Provider(provider)).SetHoursAsync([.. week, new HoursBlock(DayOfWeek.Monday, new TimeOnly(16, 0), new TimeOnly(18, 0))], ct).GetAwaiter().GetResult(), "hours.overlap"));
        var schedule = Schedule(Provider(provider)).SetHoursAsync(week, ct).Result.Value!;
        check("a provider sets six days of 08:00 to 17:00", () => schedule.WorkingHours.Count == 6);
        check("instant booking is on until the provider switches it off", () =>
            schedule.InstantBooking && Discovery().GetProfileAsync(provider, "en", ct).Result.Value!.Services.Single(s => s.Id == clean.Id).InstantBooking
            && !Discovery().GetProfileAsync(provider, "en", ct).Result.Value!.Services.Single(s => s.Id == acService.Id).InstantBooking
            && !Schedule(Provider(provider)).SetInstantBookingAsync(false, ct).Result.Value!.InstantBooking
            && !Discovery().GetProfileAsync(provider, "en", ct).Result.Value!.Services.Single(s => s.Id == clean.Id).InstantBooking);
        check("districts are de-duplicated ignoring case", () =>
            Schedule(Provider(provider)).SetDistrictsAsync(["Daun Penh", "daun penh", "Chamkar Mon"], ct).Result.Value!.Districts.Count == 2);

        // ---- Where a provider works ----
        var base1 = new MapPin(11.5782m, 104.9004m); // Toul Kork
        var near1 = new MapPin(11.5850m, 104.9100m); // about 1.3 km away
        var chamkarDoung = new MapPin(11.4950m, 104.8800m); // about 9.5 km away
        check("the distance between two pins is right (Toul Kork to Chamkar Doung is 9 to 10 km)", () => base1.DistanceKmTo(chamkarDoung) is > 9 and < 10 && base1.DistanceKmTo(base1) == 0);
        var area5 = WorkArea.Create(provider, base1, 5, clock.UtcNow);
        check("a 5 km area includes 1 km away and not 9 km away, whatever the district says", () =>
            Coverage.Serves(area5, ["Dangkao"], near1, "Sen Sok") && !Coverage.Serves(area5, ["Dangkao"], chamkarDoung, "Dangkao"));
        check("without a base the districts decide, ignoring case; nothing set means no limit", () =>
            Coverage.Serves(null, ["Sen Sok"], chamkarDoung, "sen sok") && !Coverage.Serves(null, ["Sen Sok"], near1, "Dangkao") && Coverage.Serves(null, [], near1, "Dangkao"));
        check("the base is kept to about 100 m, not the exact place", () => area5 is { Latitude: 11.578m, Longitude: 104.900m });
        check("customers see whole kilometres, never 0", () => Coverage.RoundedKm(0.1) == 1 && Coverage.RoundedKm(2.4) == 2 && Coverage.RoundedKm(2.5) == 3);
        check("a distance of 0 or 21 km is refused", () =>
            throws(() => _ = WorkArea.Create(provider, base1, 0, clock.UtcNow), "area.radius") && throws(() => _ = WorkArea.Create(provider, base1, 21, clock.UtcNow), "area.radius"));

        // ---- Availability ----
        IReadOnlyList<SlotView> Slots(Guid serviceId, DateOnly day) => Discovery().GetAvailabilityAsync(serviceId, day, ct).Result.Value!;
        check("a full working day gives 17 one-hour start times (08:00 to 16:00, every 30 minutes)", () => Slots(clean.Id, tuesday).Count == 17);
        check("today starts at least 2 hours from now (11:00 to 16:00 = 11 times)", () =>
        {
            var today = Slots(clean.Id, monday);
            return today.Count == 11 && CambodiaTime.ToLocal(today[0].Start).Hour == 11;
        });
        check("Sunday has no times", () => Slots(clean.Id, new DateOnly(2026, 12, 13)).Count == 0);
        check("more than 60 days ahead has no times", () => Slots(clean.Id, monday.AddDays(61)).Count == 0);
        var lunch = Schedule(Provider(provider)).AddTimeOffAsync(Local(tuesday, 12, 0, 120).Start, Local(tuesday, 12, 0, 120).End, "Family lunch", ct).Result.Value!;
        check("time off 12:00 to 14:00 removes the 5 start times that overlap it", () => Slots(clean.Id, tuesday).Count == 12);
        Schedule(Provider(provider)).RemoveTimeOffAsync(lunch.Id, ct).Wait();
        check("removing the time off brings the times back", () => Slots(clean.Id, tuesday).Count == 17);

        // ---- One customer, one request at a time; several customers may ask for the same time ----
        check("the same customer cannot ask twice for an overlapping time, and at most 5 requests may wait", () =>
        {
            var who = Guid.NewGuid();
            var at = Local(tuesday, 9, 0, 120);
            string? Code(IReadOnlyCollection<Booking> open, Guid from, TimeRange? time) => CamCare.Application.Features.Bookings.RequestLimits.Check(open, from, clean.Id, time)?.Code;
            Booking With(Guid otherProvider, TimeRange? time, BookingType type = BookingType.FixedPrice) =>
                Booking.Request(who, otherProvider, clean.Id, type, "USD", "Street 1", "Daun Penh", null, "Work", time, clock.UtcNow);
            var waiting = new[] { With(provider, at) };
            var untimed = new[] { With(provider, null, BookingType.QuoteBased) };
            var five = Enumerable.Range(0, 5).Select(_ => With(Guid.NewGuid(), at)).ToList();
            return Code(waiting, provider, Local(tuesday, 10, 0, 120)) == "booking.already_requested"
                && Code(waiting, provider, Local(tuesday, 11, 0, 120)) is null
                && Code(waiting, Guid.NewGuid(), at) is null
                && Code(untimed, provider, null) == "booking.already_requested" && Code(untimed, provider, at) == "booking.already_requested"
                && Code(five, provider, at) == "booking.too_many_waiting" && Code(five.Take(4).ToList(), provider, at) is null;
        });

        check("a price request to three providers counts as one waiting request", () =>
        {
            var who = Guid.NewGuid();
            Booking Ask(Guid? group) => Booking.Request(who, Guid.NewGuid(), clean.Id, BookingType.QuoteBased, "USD", "Street 1", "Daun Penh", null, "Work", null, clock.UtcNow, null, group);
            List<Booking> Groups(int count) => Enumerable.Range(0, count).SelectMany(_ => { var id = Guid.NewGuid(); return new[] { Ask(id), Ask(id), Ask(id) }; }).ToList();
            string? Code(List<Booking> open) => CamCare.Application.Features.Bookings.RequestLimits.Check(open, provider, clean.Id, null)?.Code;
            return Code(Groups(4)) is null && Code(Groups(5)) == "booking.too_many_waiting";
        });

        // ---- Requesting a fixed-price booking ----
        var nine = Local(tuesday, 9, 0, 60);
        RequestBookingCommand Book(Guid serviceId, TimeRange? slot) =>
            new(serviceId, null, "[Street 1]", "Daun Penh", "Kitchen and living room", slot?.Start, slot?.End);
        check("a time that is not on the 30-minute grid is refused", () =>
            Request(Customer(customer)).HandleAsync(Book(clean.Id, Local(tuesday, 8, 15, 60)), ct).Result.Failure?.Code == "booking.slot_unavailable");
        check("a time with the wrong length is refused", () =>
            Request(Customer(customer)).HandleAsync(Book(clean.Id, Local(tuesday, 9, 0, 90)), ct).Result.Failure?.Code == "booking.slot_unavailable");
        check("a time outside working hours is refused", () =>
            Request(Customer(customer)).HandleAsync(Book(clean.Id, Local(tuesday, 18, 0, 60)), ct).Result.Failure?.Code == "booking.slot_unavailable");
        var created = Request(Customer(customer)).HandleAsync(Book(clean.Id, nine), ct).Result;
        check("a customer requests Tuesday 09:00", () => created.IsSuccess && created.Value!.Status == BookingStatus.Requested);
        var bookingId = created.Value!.Id;
        check("a request alone does not hold the time, so others may still ask for it", () => Slots(clean.Id, tuesday).Any(s => s.Start == nine.Start));
        var rival = Request(Customer(customer2)).HandleAsync(Book(clean.Id, nine), ct).Result.Value!;
        BookingView Seen(ICurrentUser who, Guid id) => new BookingLabeler(new MemBookingLabels(m), m, m, clock, who)
            .ApplyAsync([Life(who).GetAsync(id, ct).Result.Value!], "en", ct).Result.Single();
        var waiting = Seen(Provider(provider), rival.Id);
        var listed = m.Services.Single(s => s.Id == clean.Id).BasePrice;
        check("before accepting a fixed-price request, the provider sees the price, the commission and what they receive", () =>
            waiting.Total == listed && waiting.CommissionAmount > 0 && waiting.ProviderEarnings == listed - waiting.CommissionAmount);
        check("the customer still sees no commission or earnings on it", () => Seen(Customer(customer2), rival.Id) is { CommissionAmount: null, ProviderEarnings: null });

        // ---- Who may see and do what ----
        check("the provider does not see the street address before accepting", () =>
            Life(Provider(provider)).GetAsync(bookingId, ct).Result.Value!.AddressLine is null);
        check("the customer sees their address", () => Life(Customer(customer)).GetAsync(bookingId, ct).Result.Value!.AddressLine == "[Street 1]");
        check("someone else gets not-found, so booking ids reveal nothing", () =>
            Life(Customer(stranger)).GetAsync(bookingId, ct).Result.Failure?.Kind == ErrorKind.NotFound);
        check("the customer cannot accept their own request", () =>
            Life(Customer(customer)).AcceptAsync(bookingId, ct).Result.Failure?.Code == "booking.provider_only");

        // ---- Accepting puts the booking on hold for payment ----
        var accepted = Life(Provider(provider)).AcceptAsync(bookingId, ct).Result.Value!;
        check("accepting a fixed-price job moves it to payment at the listed price", () =>
            accepted.Status == BookingStatus.PaymentPending && accepted.Total == 25m);
        check("with no override the commission is 12%: 3.00, so the provider earns 22.00", () =>
            accepted.CommissionAmount == 3.00m && accepted.ProviderEarnings == 22.00m);
        check("the customer does not see the commission", () => Life(Customer(customer)).GetAsync(bookingId, ct).Result.Value!.CommissionAmount is null);
        check("the held time disappears from the free times", () => Slots(clean.Id, tuesday).All(s => s.Start != nine.Start));
        check("the times next to it stay free (08:00 and 10:00)", () =>
            Slots(clean.Id, tuesday).Count(s => s.Start == Local(tuesday, 8, 0, 60).Start || s.Start == Local(tuesday, 10, 0, 60).Start) == 2);
        IReadOnlyList<SlotStateView> DaySlots(Guid serviceId, DateOnly day) => Discovery().GetDaySlotsAsync(serviceId, day, ct).Result.Value!;
        check("with taken times, Tuesday still lists all 17 times", () => DaySlots(clean.Id, tuesday).Count == 17);
        check("the held hour marks 08:30, 09:00 and 09:30 as taken, the other 14 free", () =>
        {
            var day = DaySlots(clean.Id, tuesday);
            var taken = day.Where(s => !s.Available).Select(s => CambodiaTime.ToLocal(s.Start).ToString("HH:mm")).ToList();
            return taken.SequenceEqual(["08:30", "09:00", "09:30"]) && day.Count(s => s.Available) == 14;
        });
        check("time off is left out instead of shown as taken", () =>
        {
            var off = Schedule(Provider(provider)).AddTimeOffAsync(Local(tuesday, 15, 0, 120).Start, Local(tuesday, 15, 0, 120).End, "Dentist", ct).Result.Value!;
            var day = DaySlots(clean.Id, tuesday);
            Schedule(Provider(provider)).RemoveTimeOffAsync(off.Id, ct).Wait();
            return day.Count == 13 && day.Count(s => !s.Available) == 3; // 15:00-17:00 off removes 14:30, 15:00, 15:30, 16:00
        });
        var week7 = Discovery().GetDaysAsync(clean.Id, monday, 7, ct).Result.Value!;
        check("the day picker gets 7 days: today 11 of 11, Tuesday 14 of 17, Sunday closed", () =>
            week7.Count == 7 && week7[0] is { Free: 11, Total: 11 } && week7[1] is { Free: 14, Total: 17 } && week7[6] is { Free: 0, Total: 0 } && week7[6].Date.DayOfWeek == DayOfWeek.Sunday);
        check("today says too late when no job fits after the 2 hours' notice, which is not the same as closed", () =>
        {
            var before = clock.UtcNow;
            DayAvailabilityView At(DateOnly day, int hour)
            {
                clock.Set(Local(day, hour, 0, 30).Start);
                return Discovery().GetDaysAsync(clean.Id, day, 1, ct).Result.Value![0];
            }

            var morning = At(monday, 7);
            var evening = At(monday, 16);
            var sunday = At(monday.AddDays(6), 16);
            clock.Set(before);
            return morning is { Total: > 0, TooLate: false } && evening is { Total: 0, TooLate: true } && sunday is { Total: 0, TooLate: false }
                && week7.All(d => !d.TooLate);
        });
        check("the day picker refuses 0 or more than 31 days", () =>
            Discovery().GetDaysAsync(clean.Id, monday, 0, ct).Result.Failure?.Code == "availability.days"
            && Discovery().GetDaysAsync(clean.Id, monday, 32, ct).Result.Failure?.Code == "availability.days");
        check("a service that does not exist gives not-found for days and taken times", () =>
            Discovery().GetDaysAsync(Guid.NewGuid(), monday, 7, ct).Result.Failure?.Kind == ErrorKind.NotFound
            && Discovery().GetDaySlotsAsync(Guid.NewGuid(), tuesday, ct).Result.Failure?.Kind == ErrorKind.NotFound);
        check("a new request for the held time is refused", () =>
            Request(Customer(stranger)).HandleAsync(Book(clean.Id, nine), ct).Result.Failure?.Code == "booking.slot_unavailable");
        check("the rival request for the same time can only be declined now", () =>
            Life(Provider(provider)).DeclineAsync(rival.Id, "Already booked at that time", ct).Result.Value!.Status == BookingStatus.Declined);

        // ---- Time limits ----
        var timeouts = new ProcessTimeoutsHandler(m, m, alerts, new BookingChatPoster(chats, pushed, views), clock);
        clock.Advance(TimeSpan.FromMinutes(14));
        check("the payment hold lasts 15 minutes", () => timeouts.HandleAsync(ct).Result == 0);
        clock.Advance(TimeSpan.FromMinutes(1));
        check("after 15 minutes without payment the booking expires", () =>
            timeouts.HandleAsync(ct).Result == 1 && m.Bookings.Single(b => b.Id == bookingId).Status == BookingStatus.Expired);
        check("the expired hold frees the time again", () => Slots(clean.Id, tuesday).Any(s => s.Start == nine.Start));

        // ---- The paid path: KHQR (Phase 8) ----
        var second = Request(Customer(customer)).HandleAsync(Book(clean.Id, nine), ct).Result.Value!;
        Life(Provider(provider)).AcceptAsync(second.Id, ct).Wait();
        var gateway = new FakeKhqrGateway();
        var payments = new MemPayments(m);
        var merchant = new KhqrMerchant("camcare@devb", "CamCare", "Phnom Penh");
        var confirmer = new PaymentConfirmer(gateway, payments, merchant, m, m, alerts, clock, m, m.Extras, new BookingChatPoster(chats, pushed, views));
        PaymentHandler Pay(ICurrentUser u) => new(u, m, payments, m.Extras, confirmer, gateway, merchant, m, m, clock);
        var due = m.Bookings.Single(b => b.Id == second.Id);

        check("the provider cannot start a payment", () => Pay(Provider(provider)).StartKhqrAsync(second.Id, ct).Result.Failure?.Code == "payment.customer_only");
        check("a stranger cannot see the booking to pay", () => Pay(Customer(stranger)).StartKhqrAsync(second.Id, ct).Result.Failure?.Kind == ErrorKind.NotFound);
        gateway.Down = true;
        check("no code is given while Bakong can't confirm payments, so nobody pays into the dark", () =>
            Pay(Customer(customer)).StartKhqrAsync(second.Id, ct).Result.Failure is { Kind: ErrorKind.Unavailable, Code: "payment.unavailable" } && payments.Count == 0);
        gateway.Down = false;
        var firstCode = Pay(Customer(customer)).StartKhqrAsync(second.Id, ct).Result.Value!;
        check("the KHQR code carries the booking total, the booking code and a valid CRC", () =>
        {
            var fields = Khqr.Parse(firstCode.Qr!);
            return Khqr.HasValidCrc(firstCode.Qr!) && fields["54"] == Khqr.FormatAmount(due.Total!.Value, "USD")
                && Khqr.Parse(fields["62"])["01"] == due.Code && due.Code.StartsWith("CC-", StringComparison.Ordinal)
                && firstCode.Amount == due.Total && firstCode.Status == PaymentStatus.Pending;
        });
        check("the code expires after 10 minutes", () => firstCode.ExpiresAt == clock.UtcNow.AddMinutes(10));
        check("asking again gives the same code, not a second one", () =>
            Pay(Customer(customer)).StartKhqrAsync(second.Id, ct).Result.Value!.Id == firstCode.Id && payments.Count == 1);
        check("before the transfer the payment stays pending", () =>
            Pay(Customer(customer)).GetAsync(firstCode.Id, ct).Result.Value!.Status == PaymentStatus.Pending);
        gateway.Down = true;
        check("when Bakong does not answer, the payment simply stays pending", () =>
            Pay(Customer(customer)).GetAsync(firstCode.Id, ct).Result.Value!.Status == PaymentStatus.Pending);
        gateway.Down = false;
        check("the provider can see the payment of their booking", () =>
            Pay(Provider(provider)).GetAsync(firstCode.Id, ct).Result.Value!.Qr is not null);
        check("a stranger cannot see the payment", () => Pay(Customer(stranger)).GetAsync(firstCode.Id, ct).Result.Failure?.Kind == ErrorKind.NotFound);

        clock.Advance(TimeSpan.FromMinutes(11));
        check("an unpaid code closes when it expires", () => Pay(Customer(customer)).GetAsync(firstCode.Id, ct).Result.Value!.Status == PaymentStatus.Failed);
        var codeA = Pay(Customer(customer)).StartKhqrAsync(second.Id, ct).Result.Value!;
        check("a new code stops 2 minutes before the 15-minute hold ends", () =>
            codeA.Id != firstCode.Id && codeA.ExpiresAt == due.StatusChangedAt.AddMinutes(13) && codeA.Md5 != firstCode.Md5);

        // A transfer of the wrong amount: the payment fails (staff refund it), the booking still waits, a new code can be made.
        gateway.Report(codeA.Md5!, due.Total!.Value - 1m, "USD");
        var wrong = Pay(Customer(customer)).GetAsync(codeA.Id, ct).Result.Value!;
        check("a transfer of the wrong amount never pays the booking: payment failed, booking still waits", () =>
            wrong.Status == PaymentStatus.Failed && due.Status == BookingStatus.PaymentPending && payments.Events.Count == 1 && payments.Ledger.Count == 0);

        var codeB = Pay(Customer(customer)).StartKhqrAsync(second.Id, ct).Result.Value!;
        gateway.Report(codeB.Md5!, due.Total!.Value, "USD", toAccount: "someone@else");
        check("a transfer to another Bakong account never pays the booking", () =>
            Pay(Customer(customer)).GetAsync(codeB.Id, ct).Result.Value!.Status == PaymentStatus.Failed && due.Status == BookingStatus.PaymentPending);

        var lastCode = Pay(Customer(customer)).StartKhqrAsync(second.Id, ct).Result.Value!;

        // The customer pays and closes the app: the background checker finds the transfer.
        gateway.Report(lastCode.Md5!, due.Total!.Value, "USD", toAccount: "CAMCARE@devb");
        var checker = new CheckPendingPaymentsHandler(payments, m, confirmer);
        check("the background checker lists the pending payment", () => checker.ListAsync(ct).Result.SequenceEqual([lastCode.Id]));
        check("the background checker confirms it: payment succeeded, booking paid", () =>
            checker.ConfirmOneAsync(lastCode.Id, ct).Result == ConfirmOutcome.Paid && due.Status == BookingStatus.Paid);
        var paid = Pay(Customer(customer)).GetAsync(lastCode.Id, ct).Result.Value!;
        check("the app then sees it paid, with the time, and the code is hidden", () =>
            paid.Status == PaymentStatus.Succeeded && paid.BookingStatus == BookingStatus.Paid && paid.PaidAt == clock.UtcNow && paid.Qr is null);
        check("the gateway's answer is kept once per transfer", () => payments.Events.Count == 3 && payments.Events.Last().GatewayEventId == "bakong:hash-" + lastCode.Md5![..8]);
        check("the ledger has three lines that balance: received = provider earnings + commission", () =>
        {
            var lines = payments.Ledger.Where(l => l.PaymentId == lastCode.Id).ToList();
            var debit = lines.Where(l => l.Direction == LedgerDirection.Debit).Sum(l => l.Amount);
            var credit = lines.Where(l => l.Direction == LedgerDirection.Credit).Sum(l => l.Amount);
            var earning = lines.Single(l => l.EntryType == LedgerEntryType.ProviderEarning);
            var commission = lines.Single(l => l.EntryType == LedgerEntryType.PlatformCommission);
            return lines.Count == 3 && debit == due.Total && credit == due.Total
                && earning.AccountId == provider && earning.Amount == due.Total - due.CommissionAmount
                && commission.Amount == due.CommissionAmount && lines.All(l => l.BookingId == due.Id);
        });
        check("a paid booking gets no new code", () => Pay(Customer(customer)).StartKhqrAsync(second.Id, ct).Result.Failure?.Code == "payment.not_due");
        check("nothing is left for the background checker", () => checker.ListAsync(ct).Result.Count == 0);
        check("the booking code was saved after the payment, as the database requires", () => m.SaveChangesAsync(ct).IsCompletedSuccessfully);
        check("a paid booking cannot be cancelled by the customer here", () =>
            throws(() => _ = Life(Customer(customer)).CancelAsync(second.Id, "Changed plans", ct).GetAwaiter().GetResult(), "booking.cancel_after_payment"));
        check("the job cannot start the day before", () =>
            throws(() => _ = Life(Provider(provider)).StartAsync(second.Id, ct).GetAwaiter().GetResult(), "booking.too_early"));
        clock.Set(nine.Start.AddMinutes(-20));
        Life(Provider(provider)).StartAsync(second.Id, ct).Wait();
        clock.Set(nine.End);
        Life(Provider(provider)).MarkDoneAsync(second.Id, ct).Wait();
        check("only the customer confirms the job", () =>
            Life(Provider(provider)).ConfirmAsync(second.Id, ct).Result.Failure?.Code == "booking.customer_only");
        check("the customer confirms and the booking is completed", () =>
            Life(Customer(customer)).ConfirmAsync(second.Id, ct).Result.Value!.Status == BookingStatus.Completed);

        // Paid while Bakong did not answer: asking for a new code finds that payment instead of asking for the money twice.
        clock.Set(start);
        var darkPayments = new MemPayments(m);
        var darkConfirmer = new PaymentConfirmer(gateway, darkPayments, merchant, m, m, alerts, clock, m, m.Extras, new BookingChatPoster(chats, pushed, views));
        var darkPay = new PaymentHandler(Customer(customer), m, darkPayments, m.Extras, darkConfirmer, gateway, merchant, m, m, clock);
        var dark = Request(Customer(customer)).HandleAsync(Book(clean.Id, Local(tuesday, 15, 0, 60)), ct).Result.Value!;
        Life(Provider(provider)).AcceptAsync(dark.Id, ct).Wait();
        var darkCode = darkPay.StartKhqrAsync(dark.Id, ct).Result.Value!;
        gateway.Report(darkCode.Md5!, darkCode.Amount, "USD");
        gateway.Down = true;
        clock.Advance(TimeSpan.FromMinutes(11));
        check("a code that ran out while Bakong was down is not replaced", () =>
            darkPay.StartKhqrAsync(dark.Id, ct).Result.Failure?.Code == "payment.unavailable" && m.Payments.Count(p => p.BookingId == dark.Id) == 1);
        gateway.Down = false;
        check("and once Bakong answers, the earlier payment counts and no second code is made", () =>
            darkPay.StartKhqrAsync(dark.Id, ct).Result.Value is { Status: PaymentStatus.Succeeded, BookingStatus: BookingStatus.Paid } found
            && found.Id == darkCode.Id && m.Payments.Count(p => p.BookingId == dark.Id) == 1);

        // ---- Quote-based path ----
        clock.Set(start);
        var quoteReq = Request(Customer(customer)).HandleAsync(Book(acService.Id, null) with { ProblemDescription = "AC leaks water" }, ct).Result.Value!;
        check("a price request without a description is refused", () =>
            throws(() => _ = Request(Customer(customer2)).HandleAsync(Book(acService.Id, null) with { ProblemDescription = " " }, ct).GetAwaiter().GetResult(), "booking.problem_required"));
        check("a price request is not accepted: the provider sends a price", () =>
            throws(() => _ = Life(Provider(provider)).AcceptAsync(quoteReq.Id, ct).GetAwaiter().GetResult(), "booking.price_first"));
        var requestFiles = new MemStorage();
        var requestPhotos = new MemAttachments();
        var photoHandler = new ChatHandler(Customer(customer), chats, m, m, pushed, requestPhotos, requestFiles, views, m, alerts, clock);
        var firstPhoto = photoHandler.AddRequestPhotoAsync(quoteReq.Id, TestImages.JpegWithGps(1), ct).Result;
        check("the customer adds a photo of the problem", () => firstPhoto.Value is { Kind: MessageKind.Photo, PhotoUrl: not null } sent && sent.BookingId == quoteReq.Id);
        check("nobody else can add one", () =>
            new ChatHandler(Provider(provider), chats, m, m, pushed, requestPhotos, requestFiles, views, m, alerts, clock).AddRequestPhotoAsync(quoteReq.Id, TestImages.JpegWithGps(1), ct).Result.Failure?.Kind == ErrorKind.NotFound);
        check("the booking page shows it, to both people", () =>
            new[] { Customer(customer), Provider(provider) }.All(u =>
                new BookingExtras(u, m, chats, requestPhotos, requestFiles, m).ApplyAsync(Life(u).GetAsync(quoteReq.Id, ct).Result.Value!, ct).Result.Photos?.Count == 1));
        photoHandler.AddRequestPhotoAsync(quoteReq.Id, TestImages.JpegWithGps(1), ct).Wait();
        photoHandler.AddRequestPhotoAsync(quoteReq.Id, TestImages.JpegWithGps(1), ct).Wait();
        check("three photos at most", () => photoHandler.AddRequestPhotoAsync(quoteReq.Id, TestImages.JpegWithGps(1), ct).Result.Failure?.Code == "booking.photo_limit");
        pushed.Messages.Clear();
        var jobSlot = Local(new DateOnly(2026, 12, 10), 9, 0, 120);
        var lines = new List<QuotationLineInput>
        {
            new(LineKind.Labor, "Labor", 1.5m, 30m),
            new(LineKind.Material, "Drain pipe", 1m, 30m),
            new(LineKind.Inspection, "Inspection fee", 1m, 10m),
        };
        // Times arrive from the app in Phnom Penh time (+07:00); storage needs them in UTC.
        var quote = new SendQuotationCommand(lines, CambodiaTime.ToLocal(start.AddDays(5)), null, CambodiaTime.ToLocal(jobSlot.Start), CambodiaTime.ToLocal(jobSlot.End));
        var v1 = Life(Provider(provider)).SendQuotationAsync(quoteReq.Id, quote, ct).Result.Value!;
        check("the provider sends a price of 85.00 straight from the request, and the booking is quoted", () =>
            v1.Versions.Single().Total == 85m && Life(Customer(customer)).GetAsync(quoteReq.Id, ct).Result.Value!.Status == BookingStatus.Quoted);
        check("only the customer decides on a quotation", () =>
            Life(Provider(provider)).DecideQuotationAsync(quoteReq.Id, v1.Versions[0].Id, QuotationDecision.Accept, ct).Result.Failure?.Code == "booking.customer_only");
        Life(Customer(customer)).DecideQuotationAsync(quoteReq.Id, v1.Versions[0].Id, QuotationDecision.RequestRevision, ct).Wait();
        var v2 = Life(Provider(provider)).SendQuotationAsync(quoteReq.Id, quote with { Lines = lines.Take(2).ToList(), Note = "Without the inspection fee" }, ct).Result.Value!;
        check("a revision creates version 2 and supersedes version 1", () =>
            v2.Versions.Count == 2 && v2.Versions[0].Status == QuotationStatus.Superseded && v2.Versions[1].Total == 75m);
        check("version 1 can no longer be accepted", () =>
            throws(() => _ = Life(Customer(customer)).DecideQuotationAsync(quoteReq.Id, v2.Versions[0].Id, QuotationDecision.Accept, ct).GetAwaiter().GetResult(), "quotation.not_pending"));
        var agreed = Life(Customer(customer)).DecideQuotationAsync(quoteReq.Id, v2.Versions[1].Id, QuotationDecision.Accept, ct).Result.Value!;

        // ---- A price for another time than the customer expects ----
        {
            DateTimeOffset eight = jobSlot.Start.AddHours(-1), half = eight.AddMinutes(30);
            QuotationLine Work(decimal price) => new(LineKind.Labor, "Work", 1m, new Money(price, "USD"));
            var q = new Quotation(Guid.NewGuid(), start);
            QuotationVersion Send(decimal price, DateTimeOffset at) => q.AddVersion([new QuotationLine(LineKind.Material, "Pipe", 1m, new Money(2m, "USD")), Work(price)], start.AddDays(1), null, start, new TimeRange(at, at.AddHours(2)));
            QuotationVersionView Latest() => QuotationView.From(q, eight).Versions[^1];
            Send(10m, eight);
            check("a price for the time the customer asked for says nothing about the time", () => Latest().PreviousStart is null && !Latest().SamePrice);
            check("the work is listed before the parts, whatever order they came in", () => Latest().Lines.Select(l => l.Description).SequenceEqual(["Work", "Pipe"]));
            Send(10m, half);
            check("the same price for 8:30 names the old time, 8:00", () => Latest().PreviousStart == eight && Latest().SamePrice);
            check("a replaced price says nothing about the time any more", () => QuotationView.From(q, eight).Versions[0].PreviousStart is null);
            Send(9m, half);
            check("a lower price for the same new time still says that the time is not the one they asked for", () => Latest().PreviousStart == eight && !Latest().SamePrice);
            Send(9m, eight);
            check("going back to the first time is a change from the last price", () => Latest().PreviousStart == half && Latest().SamePrice);
            var first = new Quotation(Guid.NewGuid(), start);
            first.AddVersion([Work(10m)], start.AddDays(1), null, start, new TimeRange(half, half.AddHours(2)));
            check("a first price for another time than asked says so, and never that the price is the same", () =>
                QuotationView.From(first, eight).Versions.Single() is { SamePrice: false } v && v.PreviousStart == eight);
            check("with no time asked for there is nothing to compare", () => QuotationView.From(first, null).Versions.Single().PreviousStart is null);
        }

        // ---- Quotation cards in the booking chat (Phase 8.6) ----
        var quoteChat = chats.Conversations.Single(c => c.CustomerId == customer && c.ProviderId == provider);
        var chatViews = views.BuildAsync(chats.Messages.Where(x => x.ConversationId == quoteChat.Id).OrderBy(x => x.SentAt).ThenBy(x => x.Kind).ToList(), ct).Result;
        check("sending a quotation opened the booking chat and posted a card", () =>
            chatViews.Count(x => x.Kind == MessageKind.Quotation) == 2 && chatViews.First(x => x.Kind == MessageKind.Quotation).SenderId == provider);
        check("the cards show the versions as they are now: version 1 superseded, version 2 accepted", () =>
        {
            var cards = chatViews.Where(x => x.Kind == MessageKind.Quotation).Select(x => x.Quotation!).ToList();
            return cards[0].VersionNo == 1 && cards[0].Status == QuotationStatus.Superseded && cards[0].Total == 85m
                && cards[1].VersionNo == 2 && cards[1].Status == QuotationStatus.Accepted && cards[1].Total == 75m;
        });
        check("each card knows its own booking", () => chatViews.Where(x => x.Quotation is not null).All(x => x.Quotation!.BookingId == quoteReq.Id));
        check("the card text works as a notification", () =>
            chatViews.Where(x => x.Kind == MessageKind.Quotation).Select(x => x.Body).SequenceEqual(["Price: $85.00", "New price: $75.00"]));
        check("the customer's decisions appear as notes in their name", () =>
            chatViews.Where(x => x.Kind == MessageKind.System && x.SenderId == customer && x.Request is null).Select(x => (x.SenderId, x.Body)).SequenceEqual([
                (customer, "Asked for a new price."), (customer, "Accepted the price: $75.00.")]));
        check("the request itself is a card in the chat, with its state as it is now and no address", () =>
            chatViews.Single(x => x.Request?.BookingId == quoteReq.Id) is { } card && card.SenderId == customer && card.Body == "Asked for a price: AC leaks water"
            && card.Request is { Status: BookingStatus.PaymentPending, Problem: "AC leaks water" });
        check("a price card shows its lines, the job time and where the booking stands", () =>
            chatViews.Last(x => x.Kind == MessageKind.Quotation).Quotation is { Lines.Count: 2, BookingStatus: BookingStatus.PaymentPending } price && price.JobStart == jobSlot.Start);
        check("each card and note was pushed live to both people", () =>
            pushed.Messages.Count == 4 && pushed.Messages.All(x => x.Users.Order().SequenceEqual(new[] { customer, provider }.Order())));
        check("a refused quotation step posts nothing", () =>
            Life(Provider(provider)).DecideQuotationAsync(quoteReq.Id, v2.Versions[1].Id, QuotationDecision.Accept, ct).Result.IsSuccess == false && pushed.Messages.Count == 4);
        check("accepting version 2 sets the price, the job time from the quotation, and waits for payment", () =>
            agreed.Status == BookingStatus.PaymentPending && agreed.Total == 75m && agreed.ScheduledStart == jobSlot.Start);
        check("the AC category's 10% override applies to the labour only: 10% of $45 (the $30 pipe is a material) is 4.50", () =>
            Life(Provider(provider)).GetAsync(quoteReq.Id, ct).Result.Value!.CommissionAmount == 4.50m);
        check("the quotation is visible to both sides", () =>
            Life(Customer(customer)).GetQuotationAsync(quoteReq.Id, ct).Result.Value!.Status == QuotationStatus.Accepted
            && Life(Customer(stranger)).GetQuotationAsync(quoteReq.Id, ct).Result.Failure?.Kind == ErrorKind.NotFound);

        // ---- Booking labels: service title and who the booking is with ----
        var labeler = new BookingLabeler(new MemBookingLabels(m), m, m, clock, Customer(customer));
        var labelled = labeler.ApplyAsync([Life(Customer(customer)).GetAsync(quoteReq.Id, ct).Result.Value!], "en", ct).Result.Single();
        check("the customer's booking shows the service title and the provider's business name", () =>
            labelled.ServiceTitle == m.Services.Single(s => s.Id == labelled.ServiceId).TitleEn && labelled.OtherPartyName == m.Providers.All.Single(p => p.Id == provider).BusinessName);
        var providerView = new BookingLabeler(new MemBookingLabels(m), m, m, clock, Provider(provider))
            .ApplyAsync([Life(Provider(provider)).GetAsync(quoteReq.Id, ct).Result.Value!], "en", ct).Result.Single();
        check("the provider sees the customer instead", () => providerView.OtherPartyName == "Customer");
        check("a stranger gets no labels for someone else's booking", () =>
            new BookingLabeler(new MemBookingLabels(m), m, m, clock, Customer(stranger)).ApplyAsync([labelled with { ServiceTitle = null, OtherPartyName = null }], "en", ct).Result.Single().ServiceTitle is null);

        // ---- Lists, search and profiles ----
        check("the provider's list shows their bookings only", () =>
        {
            var list = Life(Provider(provider)).ListAsync(asProvider: true, null, 1, 20, ct).Result.Value;
            return list.Total == 5 && list.Items.All(b => b.ProviderId == provider);
        });
        check("a page size over 50 is refused", () =>
            Discovery().SearchAsync(new ProviderSearchQuery(null, null, null, null, ProviderSort.Rating, 1, 51), ct).Result.Failure?.Kind == ErrorKind.Validation);
        check("a rating filter above 5 is refused", () =>
            Discovery().SearchAsync(new ProviderSearchQuery(null, null, 6m, null, ProviderSort.Rating, 1, 20), ct).Result.Failure?.Kind == ErrorKind.Validation);
        check("a verified provider's profile shows their active services and districts", () =>
        {
            var profile = Discovery().GetProfileAsync(provider, "en", ct).Result.Value!;
            return profile.Services.Count == 2 && profile.Districts.Count == 2;
        });
        check("an unverified provider has no public profile", () =>
            Discovery().GetProfileAsync(otherProvider, "en", ct).Result.Failure?.Kind == ErrorKind.NotFound);
        // ---- Booking and searching by distance ----
        var saved5 = Schedule(Provider(provider)).SetWorkAreaAsync(base1.Latitude, base1.Longitude, 5, ct).Result.Value!;
        check("a provider sets a base and 5 km", () => saved5.WorkArea is { RadiusKm: 5, Latitude: 11.578m } && saved5.Districts.Count == 2);
        RequestBookingCommand At(MapPin? pin) => new(clean.Id, null, "[Street 1]", "Daun Penh", null, null, null, pin?.Latitude, pin?.Longitude);
        check("booking a provider with a base needs a pin on the map", () => Request(Customer(customer)).HandleAsync(At(null), ct).Result.Failure?.Code == "booking.pin_required");
        check("a booking outside the distance is refused, even with one of their old districts", () => Request(Customer(customer)).HandleAsync(At(chamkarDoung), ct).Result.Failure?.Code == "booking.outside_area");
        ProviderSearchQuery Near(MapPin pin, bool anywhere = false) => new(null, null, null, null, ProviderSort.Distance, 1, 20) { Near = pin, Anywhere = anywhere };
        check("search near the job finds them with the distance", () => Discovery().SearchAsync(Near(near1), ct).Result.Value!.Items.Single(i => i.ProviderId == provider) is { DistanceKm: 1, Serves: true });
        check("search too far away leaves them out, unless anywhere is asked for", () =>
            Discovery().SearchAsync(Near(chamkarDoung), ct).Result.Value!.Items.All(i => i.ProviderId != provider)
            && Discovery().SearchAsync(Near(chamkarDoung, anywhere: true), ct).Result.Value!.Items.Single(i => i.ProviderId == provider) is { Serves: false });
        check("the app can ask whether a provider travels to a place", () =>
            Discovery().GetReachAsync(provider, near1, null, ct).Result.Value is { Serves: true, DistanceKm: 1, RadiusKm: 5 }
            && Discovery().GetReachAsync(provider, chamkarDoung, null, ct).Result.Value is { Serves: false }
            && Discovery().GetReachAsync(otherProvider, near1, null, ct).Result.Failure?.Kind == ErrorKind.NotFound);
        m.WorkAreas.Clear();

        Categories(Admin()).SetActiveAsync(cleaning.Id, active: false, ct).Wait();
        check("retiring a category hides its services from the profile", () =>
            Discovery().GetProfileAsync(provider, "en", ct).Result.Value!.Services.Count == 1);
        check("a service in a retired category cannot be booked", () =>
            Request(Customer(customer)).HandleAsync(Book(clean.Id, Local(tuesday, 11, 0, 60)), ct).Result.Failure?.Code == "service.inactive");

        // ---- Alerts (step 1) ----
        check("a new request alerts the provider", () => alerts.Booked.Contains((bookingId, CamCare.Application.Features.Alerts.BookingAlert.Requested)));
        check("accepting alerts the customer", () => alerts.Booked.Contains((second.Id, CamCare.Application.Features.Alerts.BookingAlert.Accepted)));
        check("an expired hold sends no 'no answer' alert (that is for requests only)", () =>
            !alerts.Booked.Contains((bookingId, CamCare.Application.Features.Alerts.BookingAlert.Expired)));
        check("a confirmed payment alerts the provider", () => alerts.Booked.Contains((second.Id, CamCare.Application.Features.Alerts.BookingAlert.Paid)));
        check("a declined request alerts the customer", () => alerts.Booked.Any(a => a.Alert == CamCare.Application.Features.Alerts.BookingAlert.Declined));

        // ---- Chat (Phase 8.4) ----
        ChatChecks.Run(check, m, chats, pushed, files, attachments, views, clock, customer: customer, stranger: stranger, provider: provider, unverifiedProvider: otherProvider,
            paidBooking: second.Id, endedBooking: bookingId);
    }
}

internal sealed class MarketClock(DateTimeOffset start) : IClock
{
    public DateTimeOffset UtcNow { get; private set; } = start;

    public void Advance(TimeSpan by) => UtcNow += by;

    public void Set(DateTimeOffset time) => UtcNow = time;
}

/// <summary>One in-memory store for every marketplace port. It applies the same filters the SQL does.</summary>
internal sealed class MemMarket : ICatalogRepository, IScheduleRepository, IBookingRepository, IQuotationRepository, ICommissionRates, IProviderSearch, IProviderDirectory, IAuditLog, IUnitOfWork
{
    public MemProviders Providers { get; } = new();
    public List<Category> Categories { get; } = [];
    public List<ProviderService> Services { get; } = [];
    public List<WorkingHours> Hours { get; } = [];
    public List<TimeOff> TimeOff { get; } = [];
    public List<ServiceArea> Areas { get; } = [];
    public List<Booking> Bookings { get; } = [];
    public List<Quotation> Quotations { get; } = [];
    public List<Payment> Payments { get; } = [];
    public MemExtraWorks Extras { get; } = new();
    private int _nextCode = 1000;
    public HashSet<(Guid Provider, Guid Category)> Approved { get; } = [];

    public void AddProvider(Guid id, string name, bool verified, Guid admin, DateTimeOffset now, params Guid[] categories)
    {
        var app = ProviderApplication.Start(id, name, ProviderType.Individual, null, now);
        app.Submit([new("national_id", "k1"), new("certificate_or_reference", "k2")], categories, ["national_id"], now);
        if (verified)
        {
            app.Approve(admin, null, now);
            foreach (var c in categories)
            {
                Approved.Add((id, c));
            }
        }

        Providers.All.Add(app);
    }

    // Catalog
    public Task<Category?> FindCategoryAsync(Guid id, CancellationToken ct) => Task.FromResult(Categories.FirstOrDefault(c => c.Id == id));
    public Task<bool> CategoryNameExistsAsync(string nameEn, Guid? exceptId, CancellationToken ct) =>
        Task.FromResult(Categories.Any(c => c.Id != exceptId && string.Equals(c.NameEn, nameEn, StringComparison.OrdinalIgnoreCase)));
    public Task AddCategoryAsync(Category category, CancellationToken ct) { Categories.Add(category); return Task.CompletedTask; }
    public Task<IReadOnlyList<Category>> ListCategoriesAsync(bool includeRetired, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<Category>>(Categories.Where(c => includeRetired || c.IsActive).ToList());
    public Task<ProviderService?> FindServiceAsync(Guid id, CancellationToken ct) => Task.FromResult(Services.FirstOrDefault(s => s.Id == id));
    public Task AddServiceAsync(ProviderService service, CancellationToken ct) { Services.Add(service); return Task.CompletedTask; }
    public Task<IReadOnlyList<ProviderService>> ListServicesAsync(Guid providerId, bool activeOnly, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<ProviderService>>(Services.Where(s => s.ProviderId == providerId && (!activeOnly || s.IsActive)).ToList());
    public Task<bool> IsApprovedForCategoryAsync(Guid providerId, Guid categoryId, CancellationToken ct) => Task.FromResult(
        Approved.Contains((providerId, categoryId))
        || Providers.All.Any(p => p.Id == providerId && p.Categories.Any(l => l.CategoryId == categoryId && l.Status == DocStatus.Approved)));

    // Schedule
    public Task<IReadOnlyList<WorkingHours>> ListHoursAsync(Guid providerId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<WorkingHours>>(Hours.Where(h => h.ProviderId == providerId).ToList());
    public Task ReplaceHoursAsync(Guid providerId, IReadOnlyList<WorkingHours> hours, CancellationToken ct)
    {
        Hours.RemoveAll(h => h.ProviderId == providerId);
        Hours.AddRange(hours);
        return Task.CompletedTask;
    }
    public Task<IReadOnlyList<TimeOff>> ListTimeOffAsync(Guid providerId, DateTimeOffset rangeStart, DateTimeOffset rangeEnd, CancellationToken ct) =>
        !Utc(rangeStart, rangeEnd) ? throw Npgsql() : Task.FromResult<IReadOnlyList<TimeOff>>(TimeOff.Where(t => t.ProviderId == providerId && t.StartsAt < rangeEnd && t.EndsAt > rangeStart).ToList());
    public Task<TimeOff?> FindTimeOffAsync(Guid id, CancellationToken ct) => Task.FromResult(TimeOff.FirstOrDefault(t => t.Id == id));
    public Task AddTimeOffAsync(TimeOff timeOff, CancellationToken ct) { TimeOff.Add(timeOff); return Task.CompletedTask; }
    public void RemoveTimeOff(TimeOff timeOff) => TimeOff.Remove(timeOff);
    public Task<IReadOnlyList<ServiceArea>> ListAreasAsync(Guid providerId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<ServiceArea>>(Areas.Where(a => a.ProviderId == providerId).ToList());
    public List<WorkArea> WorkAreas { get; } = [];
    public Task<WorkArea?> FindWorkAreaAsync(Guid providerId, CancellationToken ct) => Task.FromResult(WorkAreas.FirstOrDefault(a => a.ProviderId == providerId));
    public Task AddWorkAreaAsync(WorkArea area, CancellationToken ct) { WorkAreas.Add(area); return Task.CompletedTask; }
    public Task ReplaceAreasAsync(Guid providerId, IReadOnlyList<ServiceArea> areas, CancellationToken ct)
    {
        Areas.RemoveAll(a => a.ProviderId == providerId);
        Areas.AddRange(areas);
        return Task.CompletedTask;
    }

    // Bookings
    public Task AddAsync(Booking booking, CancellationToken ct)
    {
        // Like the database default: CC-1000 and up.
        typeof(Booking).GetProperty(nameof(Booking.Code))!.SetValue(booking, "CC-" + _nextCode++);
        Bookings.Add(booking);
        return Task.CompletedTask;
    }
    public Task<Booking?> FindAsync(Guid id, CancellationToken ct) => Task.FromResult(Bookings.FirstOrDefault(b => b.Id == id));
    public Task<(IReadOnlyList<Booking> Items, int Total)> ListAsync(BookingListQuery q, CancellationToken ct)
    {
        var mine = Bookings.Where(b => (q.AsProvider ? b.ProviderId : b.CustomerId) == q.UserId && (q.Status is null || b.Status == q.Status)
            && (q.Active is null || q.Active == (Goes(b) || (!q.AsProvider && b.RequestGroupId is { } g && Bookings.Any(o => o.RequestGroupId == g && Goes(o)))))).ToList();
        return Task.FromResult<(IReadOnlyList<Booking>, int)>((mine.Skip((q.Page - 1) * q.PageSize).Take(q.PageSize).ToList(), mine.Count));
    }
    public Task<IReadOnlyList<TimeRange>> ListHoldingRangesAsync(Guid providerId, DateTimeOffset rangeStart, DateTimeOffset rangeEnd, CancellationToken ct) =>
        !Utc(rangeStart, rangeEnd) ? throw Npgsql() : Task.FromResult<IReadOnlyList<TimeRange>>(Bookings
            .Where(b => b.ProviderId == providerId && BookingStateMachine.HoldsSlot(b.Status) && b.Slot is { } s && s.Start < rangeEnd && s.End > rangeStart)
            .Select(b => b.Slot!.Value).ToList());
    private static bool Goes(Booking b) => b.Status is not (BookingStatus.Completed or BookingStatus.Declined or BookingStatus.Expired or BookingStatus.Rejected or BookingStatus.Cancelled or BookingStatus.Refunded);
    public Task<IReadOnlyList<Booking>> ListLateJobsAsync(DateTimeOffset? after, DateTimeOffset until, int limit, CancellationToken ct) =>
        !Utc(until) ? throw Npgsql() : Task.FromResult<IReadOnlyList<Booking>>(Bookings.Where(b => b.DoneAskedAt is null && b.LateSince is { } l && l <= until && (after is null || l > after)).Take(limit).ToList());
    public Task<IReadOnlyList<Booking>> ListPaidJobsAsync(DateTimeOffset from, DateTimeOffset to, int limit, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<Booking>>(Bookings.Where(b => b.Status == BookingStatus.Paid && b.ScheduledStart > from && b.ScheduledStart <= to).Take(limit).ToList());
    public Task<IReadOnlyList<Guid>> ListUnansweredJobsAsync(DateTimeOffset askedBefore, int limit, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<Guid>>(Bookings.Where(b => b.IsAsked && b.DoneAskedAt <= askedBefore).Select(b => b.Id).Take(limit).ToList());
    public Task<IReadOnlyList<Booking>> ListDueForTimeoutAsync(DateTimeOffset now, TimeSpan remindBefore, int limit, CancellationToken ct) =>
        !Utc(now) ? throw Npgsql() : Task.FromResult<IReadOnlyList<Booking>>(Bookings.Where(b => b.Status is BookingStatus.Requested or BookingStatus.PaymentPending or BookingStatus.AwaitingConfirmation).Take(limit).ToList());
    public Task LockRequestsOfAsync(Guid customerId, CancellationToken ct) => Task.CompletedTask;
    public Task<IReadOnlyList<Booking>> ListOpenOfCustomerAsync(Guid customerId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<Booking>>(Bookings.Where(b => b.CustomerId == customerId && (BookingStateMachine.HoldsSlot(b.Status)
            || b.Status is BookingStatus.Requested or BookingStatus.Accepted or BookingStatus.InspectionScheduled or BookingStatus.Quoted)).ToList());
    /// <summary>Providers paused by their marks.</summary>
    public Dictionary<Guid, DateTimeOffset> Paused { get; } = [];

    public Task<bool> IsListedAsync(Guid providerId, CancellationToken cancellationToken) =>
        Task.FromResult(Providers.All.Any(p => p.Id == providerId && p.Status == ProviderStatus.Verified) && !Paused.ContainsKey(providerId));

    public Task<bool> BooksInstantlyAsync(Guid providerId, CancellationToken cancellationToken) =>
        Task.FromResult(Providers.All.Any(p => p.Id == providerId && p.InstantBooking));

    public Task<IReadOnlyList<Booking>> ListRequestsForTakenTimesAsync(int limit, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<Booking>>(Bookings.Where(b => WantedTime(b) is { } wanted
            && Bookings.Any(p => p.ProviderId == b.ProviderId && BookingStateMachine.IsPaidJob(p.Status) && p.Slot is { } taken && taken.Overlaps(wanted))).Take(limit).ToList());

    public Task<IReadOnlyList<Booking>> ListGroupAsync(Guid groupId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<Booking>>(Bookings.Where(b => b.RequestGroupId == groupId).ToList());

    public Task<IReadOnlyList<Booking>> ListOpenBesideChosenAsync(int limit, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<Booking>>(Bookings.Where(b => b.RequestGroupId is not null
            && b.Status is (BookingStatus.Requested or BookingStatus.Accepted or BookingStatus.InspectionScheduled or BookingStatus.Quoted or BookingStatus.PaymentPending)
            && Bookings.Any(p => p.RequestGroupId == b.RequestGroupId && (BookingStateMachine.IsPaidJob(p.Status) || p.Status == BookingStatus.Completed))).Take(limit).ToList());

    private TimeRange? WantedTime(Booking b) => b.Status switch
    {
        BookingStatus.Requested => b.Slot,
        BookingStatus.Quoted => Quotations.FirstOrDefault(q => q.BookingId == b.Id)?.Latest is { Status: QuotationStatus.Pending } price ? price.ProposedSlot : null,
        _ => null,
    };

    // Quotations
    public Task<Quotation?> FindByBookingAsync(Guid bookingId, CancellationToken ct) => Task.FromResult(Quotations.FirstOrDefault(q => q.BookingId == bookingId));
    Task IQuotationRepository.AddAsync(Quotation quotation, CancellationToken ct) { Quotations.Add(quotation); return Task.CompletedTask; }

    public Task<IReadOnlyList<Booking>> FindManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<Booking>>(Bookings.Where(b => ids.Contains(b.Id)).ToList());

    public Task<IReadOnlyList<QuotationVersion>> FindVersionsAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<QuotationVersion>>(Quotations.SelectMany(q => q.Versions).Where(v => ids.Contains(v.Id)).ToList());

    public Task<IReadOnlyDictionary<Guid, Guid>> FindVersionBookingsAsync(IReadOnlyCollection<Guid> versionIds, CancellationToken ct) =>
        Task.FromResult<IReadOnlyDictionary<Guid, Guid>>(Quotations.SelectMany(q => q.Versions.Select(v => (v.Id, q.BookingId))).Where(x => versionIds.Contains(x.Id)).ToDictionary(x => x.Id, x => x.BookingId));

    // Commission: the category override, else 12%.
    public Task<decimal> GetRateAsync(Guid providerId, Guid categoryId, DateTimeOffset now, CancellationToken ct) =>
        Task.FromResult(CommissionPolicy.Resolve(null, Categories.First(c => c.Id == categoryId).CommissionOverride, null));

    // Search is tested against PostgreSQL (camcare-search-tests.sql); here it only needs to answer.
    /// <summary>Like the search_providers function, simply: verified providers with an active service in the category, in the district.</summary>
    public Task<ProviderSearchPage> SearchAsync(ProviderSearchQuery query, CancellationToken ct)
    {
        var found = Providers.All
            .Where(p => p.Status == ProviderStatus.Verified)
            .Select(p => (Provider: p, Services: Services.Where(s => s.ProviderId == p.Id && s.IsActive && (query.CategoryId is null || s.CategoryId == query.CategoryId)).ToList()))
            .Select(x => (x.Provider, x.Services, Area: WorkAreas.FirstOrDefault(a => a.ProviderId == x.Provider.Id)))
            .Select(x => (x.Provider, x.Services, x.Area, Serves: x.Area is not null && query.Near is not null
                ? Coverage.Serves(x.Area, [], query.Near, null)
                : query.District is null || Areas.Any(a => a.ProviderId == x.Provider.Id && a.District == query.District)))
            .Where(x => x.Services.Count > 0 && (x.Serves || query.Anywhere))
            .Select(x => new ProviderSearchItem(x.Provider.Id, x.Provider.BusinessName, 0m, 0, x.Services.Min(s => s.BasePrice), x.Services[0].Currency, x.Services.Count, null)
            {
                DistanceKm = x.Area is not null && query.Near is { } near ? Coverage.RoundedKm(x.Area.Base.DistanceKmTo(near)) : null,
                Serves = x.Serves,
            })
            .OrderBy(x => query.Sort == ProviderSort.Distance ? x.DistanceKm ?? int.MaxValue : 0)
            .ToList();
        return Task.FromResult(new ProviderSearchPage(found.Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).ToList(), found.Count, query.Page, query.PageSize));
    }

    public Task<ProviderStatus?> GetStatusAsync(Guid providerId, CancellationToken ct) =>
        Task.FromResult(Providers.All.FirstOrDefault(p => p.Id == providerId)?.Status);

    public List<(Guid? ActorId, string Action, Guid? EntityId)> AuditEntries { get; } = [];

    public Task RecordAsync(Guid? actorId, string action, string entityType, Guid? entityId, CancellationToken ct)
    {
        AuditEntries.Add((actorId, action, entityId));
        return Task.CompletedTask;
    }
    /// <summary>Like Npgsql: a timestamptz value with a non-zero offset is refused when saved.</summary>
    private readonly Dictionary<Guid, BookingStatus> _savedStatus = [];
    private HashSet<Guid> _savedPaidBookings = [];

    public Task CheckpointAsync(CancellationToken ct) => SaveChangesAsync(ct);

    public Task SaveChangesAsync(CancellationToken ct)
    {
        // Like the booking_before_update trigger: a status may only move along a listed step from the last saved one.
        foreach (var booking in Bookings)
        {
            if (_savedStatus.TryGetValue(booking.Id, out var saved) && saved != booking.Status && !BookingStateMachine.CanMove(saved, booking.Status))
            {
                throw new DomainException("data.rule", $"illegal booking status change {saved} -> {booking.Status} (database rule, emulated)");
            }

            // Like the trigger: a booking becomes paid only if a succeeded payment was already saved (EF may write rows in any order).
            if (booking.Status == BookingStatus.Paid && saved != BookingStatus.Paid && !_savedPaidBookings.Contains(booking.Id))
            {
                throw new DomainException("data.rule", "a booking cannot be paid without a saved succeeded payment (database rule, emulated)");
            }

            _savedStatus[booking.Id] = booking.Status;
        }

        var times = Bookings.SelectMany(b => new DateTimeOffset?[] { b.ScheduledStart, b.ScheduledEnd, b.CreatedAt, b.UpdatedAt, b.StatusChangedAt })
            .Concat(Quotations.SelectMany(q => q.Versions).SelectMany(v => new DateTimeOffset?[] { v.ValidUntil, v.ProposedStart, v.ProposedEnd, v.CreatedAt }))
            .Concat(TimeOff.SelectMany(t => new DateTimeOffset?[] { t.StartsAt, t.EndsAt }))
            .Concat(Payments.SelectMany(p => new DateTimeOffset?[] { p.CreatedAt, p.ExpiresAt, p.PaidAt }));
        _savedPaidBookings = Payments.Where(p => p.Status == PaymentStatus.Succeeded).Select(p => p.BookingId).ToHashSet();
        return times.All(t => t is null || t.Value.Offset == TimeSpan.Zero) ? Task.CompletedTask : throw Npgsql();
    }

    private static bool Utc(params DateTimeOffset[] values) => values.All(v => v.Offset == TimeSpan.Zero);

    private static InvalidOperationException Npgsql() =>
        new("Cannot write DateTimeOffset with a non-zero offset to PostgreSQL type 'timestamp with time zone' (Npgsql rule, emulated).");
}

/// <summary>Extra work in memory, with the database's rule of one open question per job.</summary>
internal sealed class MemExtraWorks : IExtraWorkRepository
{
    public List<ExtraWork> All { get; } = [];

    public Task AddAsync(ExtraWork extra, CancellationToken ct)
    {
        if (All.Any(e => e.BookingId == extra.BookingId && e.Status == ExtraWorkStatus.Asked))
        {
            throw new DomainException("data.duplicate", "one open extra per job (database rule, emulated)");
        }

        All.Add(extra);
        return Task.CompletedTask;
    }

    public Task<ExtraWork?> FindAsync(Guid id, CancellationToken ct) => Task.FromResult(All.FirstOrDefault(e => e.Id == id));

    public Task<ExtraWork?> FindOpenAsync(Guid bookingId, CancellationToken ct) => Task.FromResult(All.FirstOrDefault(e => e.BookingId == bookingId && e.Status == ExtraWorkStatus.Asked));

    public Task<IReadOnlyList<ExtraWork>> ListAsync(Guid bookingId, CancellationToken ct) => Task.FromResult<IReadOnlyList<ExtraWork>>(All.Where(e => e.BookingId == bookingId).ToList());

    public Task<IReadOnlyList<ExtraWork>> FindManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct) => Task.FromResult<IReadOnlyList<ExtraWork>>(All.Where(e => ids.Contains(e.Id)).ToList());

    /// <summary>A payment's own commission: the extra's, or the booking's without its extras.</summary>
    public decimal? CommissionOf(Payment payment, Booking booking) => payment.ExtraWorkId is { } id
        ? All.First(e => e.Id == id).CommissionAmount
        : booking.CommissionAmount - All.Where(e => e.BookingId == booking.Id).Sum(e => e.CommissionAmount ?? 0m);
}

internal sealed class FakeKhqrGateway : IKhqrGateway
{
    private readonly Dictionary<string, GatewayCheck> _reports = new(StringComparer.Ordinal);

    public bool Down { get; set; }

    public void Report(string md5, decimal amount, string currency, string? toAccount = null) =>
        _reports[md5] = new GatewayCheck(true, "hash-" + md5[..8], amount, currency, toAccount, "{\"responseCode\":0}");

    public Task<GatewayCheck> CheckAsync(string md5, CancellationToken cancellationToken) =>
        Down ? throw new GatewayUnavailableException("test: Bakong is down")
             : Task.FromResult(_reports.TryGetValue(md5, out var r) ? r : GatewayCheck.NotPaid);
}

internal sealed class MemPayments(MemMarket market) : IPaymentRepository
{
    public int Count => market.Payments.Count;

    public List<PaymentEvent> Events { get; } = [];

    public List<LedgerEntry> Ledger { get; } = [];

    public Task AddEventAsync(PaymentEvent paymentEvent, CancellationToken cancellationToken)
    {
        // Like the unique gateway_event_id column.
        if (Events.Any(e => e.GatewayEventId == paymentEvent.GatewayEventId))
        {
            throw new DomainException("data.duplicate", "payment event recorded twice (database rule, emulated)");
        }

        Events.Add(paymentEvent);
        return Task.CompletedTask;
    }

    public Task AddLedgerEntriesAsync(IEnumerable<LedgerEntry> entries, CancellationToken cancellationToken) { Ledger.AddRange(entries); return Task.CompletedTask; }

    public Task AddAsync(Payment payment, CancellationToken cancellationToken) { market.Payments.Add(payment); return Task.CompletedTask; }

    public Task<Payment?> FindAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(market.Payments.FirstOrDefault(p => p.Id == id));

    public Task<Payment?> FindPendingForBookingAsync(Guid bookingId, CancellationToken cancellationToken) =>
        Task.FromResult(market.Payments.Where(p => p.BookingId == bookingId && p.ExtraWorkId is null && p.Status == PaymentStatus.Pending).OrderByDescending(p => p.CreatedAt).FirstOrDefault());

    public Task<Payment?> FindPendingForExtraAsync(Guid extraWorkId, CancellationToken cancellationToken) =>
        Task.FromResult(market.Payments.Where(p => p.ExtraWorkId == extraWorkId && p.Status == PaymentStatus.Pending).OrderByDescending(p => p.CreatedAt).FirstOrDefault());

    public Task<IReadOnlyList<Payment>> ListPendingAsync(int limit, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Payment>>(market.Payments.Where(p => p.Status == PaymentStatus.Pending).OrderBy(p => p.CreatedAt).Take(limit).ToList());
}

/// <summary>In-memory labels: the service's English title and the provider's business name (or "Customer" for providers).</summary>
internal sealed class MemBookingLabels(MemMarket market) : IBookingLabelSource
{
    public Task<IReadOnlyDictionary<Guid, BookingLabel>> GetAsync(IReadOnlyCollection<Guid> bookingIds, Guid viewerId, string language, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<Guid, BookingLabel>>(market.Bookings
            .Where(b => bookingIds.Contains(b.Id) && (b.CustomerId == viewerId || b.ProviderId == viewerId))
            .ToDictionary(b => b.Id, b => new BookingLabel(
                market.Services.FirstOrDefault(s => s.Id == b.ServiceId)?.TitleEn ?? "Service",
                b.CustomerId == viewerId ? market.Providers.All.FirstOrDefault(p => p.Id == b.ProviderId)?.BusinessName ?? "CamCare user" : "Customer",
                market.Quotations.FirstOrDefault(q => q.BookingId == b.Id)?.Status)
            {
                OthersWaiting = b.ProviderId == viewerId ? Same(b, BookingStatus.Requested).Count(o => o.CustomerId != b.CustomerId) : 0,
                TimeHeld = Same(b, BookingStatus.PaymentPending).Any(),
                AskedProviders = b.RequestGroupId is null ? 1 : market.Bookings.Count(o => o.RequestGroupId == b.RequestGroupId),
            }));

    private IEnumerable<Booking> Same(Booking b, BookingStatus status) =>
        b is { Status: BookingStatus.Requested, BookingType: BookingType.FixedPrice, Slot: { } slot }
            ? market.Bookings.Where(o => o.Id != b.Id && o.ProviderId == b.ProviderId && o.Status == status && o.BookingType == BookingType.FixedPrice && o.Slot is { } s && s.Overlaps(slot))
            : [];
}

/// <summary>Reviews in memory with the database's rules (one per booking, completed bookings only), for the self-checks.</summary>
internal sealed class MemReviewStore(MemMarket market) : CamCare.Application.Features.Reviews.IReviewStore, IMemReviewBook
{
    public Dictionary<Guid, (string Reason, Guid? By, DateTimeOffset At)> Hidden { get; } = [];

    public void Refresh(Guid providerId)
    {
    }

    public List<(Guid Id, CamCare.Application.Features.Reviews.NewReview Review)> All { get; } = [];

    public Task<CamCare.Application.Features.Reviews.MyReview?> FindForBookingAsync(Guid bookingId, CancellationToken ct) =>
        Task.FromResult(All.Where(r => r.Review.BookingId == bookingId)
            .Select(r => new CamCare.Application.Features.Reviews.MyReview(r.Review.Rating, r.Review.Comment, r.Review.CreatedAt) { Reasons = r.Review.Reasons }).FirstOrDefault());

    public Task<bool> AddAsync(CamCare.Application.Features.Reviews.NewReview review, CancellationToken ct)
    {
        var booking = market.Bookings.FirstOrDefault(b => b.Id == review.BookingId);
        if (booking is null || booking.Status != BookingStatus.Completed || booking.CustomerId != review.CustomerId)
        {
            throw new InvalidOperationException("only the customer of a completed booking can review it");
        }

        if (All.Any(r => r.Review.BookingId == review.BookingId))
        {
            return Task.FromResult(false);
        }

        All.Add((Guid.NewGuid(), review));
        return Task.FromResult(true);
    }

    public Task<(IReadOnlyList<CamCare.Application.Features.Reviews.ReviewRecord> Items, int Total)> ListForProviderAsync(Guid providerId, int skip, int take, CancellationToken ct)
    {
        var mine = All.Where(r => r.Review.ProviderId == providerId && !Hidden.ContainsKey(r.Id)).OrderByDescending(r => r.Review.CreatedAt).ToList();
        IReadOnlyList<CamCare.Application.Features.Reviews.ReviewRecord> items = mine.Skip(skip).Take(take)
            .Select(r => new CamCare.Application.Features.Reviews.ReviewRecord(r.Id, "Srey Pov Chan", r.Review.Rating, r.Review.Comment, "AC cleaning", "សម្អាតម៉ាស៊ីនត្រជាក់", r.Review.CreatedAt) { Reasons = r.Review.Reasons })
            .ToList();
        return Task.FromResult((items, mine.Count));
    }

    public Task<int> CountCompletedJobsAsync(Guid providerId, CancellationToken ct) =>
        Task.FromResult(market.Bookings.Count(b => b.ProviderId == providerId && b.Status == BookingStatus.Completed));
}
