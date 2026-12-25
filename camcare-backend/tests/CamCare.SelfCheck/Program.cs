// A small regression check with no test framework, so it runs anywhere with only the .NET SDK.
// Usage: dotnet run --project tests/CamCare.SelfCheck -- db/camcare-schema.sql
// Phase 11 adds a full xunit test suite on top of this.
using System.Text.RegularExpressions;
using CamCare.Application.Abstractions;
using CamCare.Application.Common;
using CamCare.Application.Features.Categories;
using CamCare.Domain;
using CamCare.Domain.Bookings;
using CamCare.Domain.Common;
using CamCare.Domain.Quotations;

var passed = 0;
var failed = 0;

void Check(string name, Func<bool> condition)
{
    bool ok;
    try { ok = condition(); }
    catch (Exception ex) { ok = false; Console.WriteLine($"  exception: {ex.Message}"); }
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}");
    if (ok) { passed++; } else { failed++; }
}

bool Throws(Action action, string code)
{
    try { action(); return false; }
    catch (DomainException ex) { return ex.Code == code; }
}

var now = new DateTimeOffset(2026, 12, 7, 2, 0, 0, TimeSpan.Zero);
var customer = Guid.NewGuid();
var provider = Guid.NewGuid();
var service = Guid.NewGuid();

Booking NewBooking(TimeRange? slot = null) => Booking.Request(customer, provider, service, BookingType.QuoteBased, "USD", "[Street]", "Daun Penh", null, "AC leaks", slot, now);

// ---- Database and code must agree on the legal booking moves ----
var sqlPath = args.Length > 0 ? args[0] : "db/camcare-schema.sql";
if (File.Exists(sqlPath))
{
    var sql = File.ReadAllText(sqlPath);
    var block = Regex.Match(sql, @"INSERT INTO booking_status_transitions.*?;", RegexOptions.Singleline).Value;
    string Pascal(string s) => string.Concat(s.Split('_').Select(p => char.ToUpperInvariant(p[0]) + p[1..]));
    var fromSql = Regex.Matches(block, @"\('(\w+)',\s*'(\w+)'\)")
        .Select(m => (Enum.Parse<BookingStatus>(Pascal(m.Groups[1].Value)), Enum.Parse<BookingStatus>(Pascal(m.Groups[2].Value))))
        .ToHashSet();
    var fromCode = BookingStateMachine.AllMoves().ToHashSet();
    Check($"state machine equals the database seed ({fromCode.Count} moves)", () => fromSql.SetEquals(fromCode));
}
else
{
    Console.WriteLine($"SKIP  database comparison ({sqlPath} not found)");
}

// ---- Money ----
Check("12% of 85.00 is 10.20", () => new Money(85m, "USD").Percent(12).Amount == 10.20m);
Check("a half rounds away from zero, like PostgreSQL (0.005 becomes 0.01)", () => new Money(0.005m, "USD").Amount == 0.01m);
Check("1.5 x 30.00 is 45.00", () => new Money(30m, "USD").Multiply(1.5m).Amount == 45.00m);
Check("different currencies cannot be added", () => Throws(() => _ = new Money(1, "USD") + new Money(1, "KHR"), "money.mismatch"));
Check("a negative amount is rejected", () => Throws(() => _ = new Money(-1, "USD"), "money.negative"));
Check("a lower-case currency is rejected", () => Throws(() => _ = new Money(1, "usd"), "money.currency"));

// ---- Time ----
var nineToTen = new TimeRange(now, now.AddHours(1));
Check("overlapping ranges overlap", () => nineToTen.Overlaps(new TimeRange(now.AddMinutes(30), now.AddMinutes(90))));
Check("ranges that only touch do not overlap", () => !nineToTen.Overlaps(new TimeRange(now.AddHours(1), now.AddHours(2))));
Check("a range given with a +07:00 offset is stored in UTC", () => new TimeRange(new DateTimeOffset(2026, 12, 7, 9, 0, 0, TimeSpan.FromHours(7)), new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.FromHours(7))).Start.Offset == TimeSpan.Zero);
Check("an end before the start is rejected", () => Throws(() => _ = new TimeRange(now, now.AddHours(-1)), "time.range"));

// ---- Booking ----
Booking FixedBooking(TimeRange slot) => Booking.Request(customer, provider, service, BookingType.FixedPrice, "USD", "[Street]", "Daun Penh", null, null, slot, now);
var tomorrowTen = new TimeRange(now.AddDays(1).AddHours(1), now.AddDays(1).AddHours(2));

Check("a new booking starts as requested", () => NewBooking().Status == BookingStatus.Requested);
Check("a user cannot book themselves", () => Throws(() => Booking.Request(provider, provider, service, BookingType.QuoteBased, "USD", "x", "y", null, null, null, now), "booking.self"));
Check("a booking needs an address", () => Throws(() => Booking.Request(customer, provider, service, BookingType.QuoteBased, "USD", " ", "y", null, null, null, now), "booking.address"));
Check("a map pin is kept to 6 decimals", () => Booking.Request(customer, provider, service, BookingType.QuoteBased, "USD", "x", "y", null, null, null, now, new MapPin(11.55637512m, 104.92820951m)) is { Latitude: 11.556375m, Longitude: 104.928210m });
Check("a booking works without a map pin", () => NewBooking() is { Latitude: null, Longitude: null });
Check("a map pin outside Phnom Penh is refused", () => Throws(() => _ = new MapPin(37.785834m, -122.406417m), "booking.pin_outside"));
Check("a fixed-price booking needs a time", () => Throws(() => Booking.Request(customer, provider, service, BookingType.FixedPrice, "USD", "x", "y", null, null, null, now), "booking.slot_required"));
Check("requested to paid is illegal", () => Throws(() => NewBooking().MoveTo(BookingStatus.Paid, now), "booking.illegal_transition"));
Check("the full quote-based path works", () =>
{
    var b = NewBooking();
    b.Accept(null, 12m, now);
    b.ScheduleInspection(tomorrowTen, now);
    b.MarkQuoted(now);
    b.MarkQuoted(now.AddMinutes(5)); // a second version keeps it quoted
    b.AgreePrice(new Money(85m, "USD"), 12m, Guid.NewGuid(), tomorrowTen, now);
    b.MarkPaid(true, now);
    b.Start(tomorrowTen.Start.AddMinutes(-30));
    b.MarkDone(tomorrowTen.End);
    b.Confirm(tomorrowTen.End.AddHours(1));
    return b.Status == BookingStatus.Completed && b.Total == 85m && b.CommissionAmount == 10.20m && b.CommissionRate == 12m;
});
Check("a fixed-price booking goes straight to payment when accepted", () =>
{
    var b = FixedBooking(tomorrowTen);
    b.Accept(25m, 12m, now);
    return b.Status == BookingStatus.PaymentPending && b.Total == 25m && b.CommissionAmount == 3.00m;
});
Check("a fixed-price service without a price cannot be accepted", () => Throws(() => FixedBooking(tomorrowTen).Accept(null, 12m, now), "booking.no_price"));
Check("a fixed-price booking has no inspection", () =>
{
    var b = FixedBooking(tomorrowTen);
    return Throws(() => b.ScheduleInspection(tomorrowTen, now), "booking.no_inspection");
});
Check("an inspection in the past is refused", () =>
{
    var b = NewBooking();
    b.Accept(null, 12m, now);
    return Throws(() => b.ScheduleInspection(new TimeRange(now.AddHours(-2), now.AddHours(-1)), now), "booking.inspection_past");
});
Booking Visit(TimeRange? wanted)
{
    var b = Booking.Request(customer, provider, service, BookingType.QuoteBased, "USD", "Street 1", "Daun Penh", null, null, wanted, now);
    b.Accept(null, 12m, now);
    return b;
}

var tomorrowThree = new TimeRange(tomorrowTen.Start.AddHours(5), tomorrowTen.End.AddHours(5));
Check("a visit at the customer's own time, or when they left the time open, is booked at once", () =>
    Visit(tomorrowTen) is { } same && same.ProposeVisit(tomorrowTen, null, now) && same.Status == BookingStatus.InspectionScheduled
    && Visit(null) is { } open && open.ProposeVisit(tomorrowThree, null, now) && open.ScheduledStart == tomorrowThree.Start);
Check("another time than the customer's waits for their answer", () =>
{
    var b = Visit(tomorrowTen);
    var booked = b.ProposeVisit(tomorrowThree, null, now);
    var waits = !booked && b.Status == BookingStatus.Accepted && b.ScheduledStart == tomorrowTen.Start && b.ProposedVisitStart == tomorrowThree.Start;
    b.AnswerVisit(tomorrowThree.Start, true, now);
    return waits && b.Status == BookingStatus.InspectionScheduled && b.ScheduledStart == tomorrowThree.Start && b.ProposedVisitStart is null;
});
Check("a booked visit keeps its time until the customer accepts the new one", () =>
{
    var b = Visit(tomorrowTen);
    b.ProposeVisit(tomorrowTen, null, now);
    var noReason = Throws(() => b.ProposeVisit(tomorrowThree, " ", now), "booking.visit_reason");
    b.ProposeVisit(tomorrowThree, "Another job runs late", now);
    var stays = b.ScheduledStart == tomorrowTen.Start;
    b.AnswerVisit(tomorrowThree.Start, false, now);
    var kept = b.ScheduledStart == tomorrowTen.Start && b.ProposedVisitStart is null && b.ProposedVisitReason is null;
    b.ProposeVisit(tomorrowThree, "Another job runs late", now);
    b.AnswerVisit(tomorrowThree.Start, true, now);
    return noReason && stays && kept && b.ScheduledStart == tomorrowThree.Start && b.Status == BookingStatus.InspectionScheduled;
});
Check("a customer cannot accept a time the provider has changed since, or one that has passed", () =>
{
    var b = Visit(tomorrowTen);
    b.ProposeVisit(tomorrowThree, null, now);
    return Throws(() => b.AnswerVisit(tomorrowTen.Start, true, now), "booking.visit_changed")
        && Throws(() => b.AnswerVisit(tomorrowThree.Start, true, tomorrowThree.End), "booking.inspection_past")
        && b.Status == BookingStatus.Accepted;
});
Check("a quotation or a cancellation ends the question about the visit", () =>
{
    var q = Visit(tomorrowTen);
    q.ProposeVisit(tomorrowThree, null, now);
    q.MarkQuoted(now);
    var c = Visit(tomorrowTen);
    c.ProposeVisit(tomorrowThree, null, now);
    c.Cancel("Not needed", false, now);
    return q.ProposedVisitStart is null && c.ProposedVisitStart is null;
});
Check("a price cannot be agreed without a job time", () =>
{
    var b = NewBooking();
    b.Accept(null, 12m, now);
    b.MarkQuoted(now);
    return Throws(() => b.AgreePrice(new Money(85m, "USD"), 12m, null, null, now), "booking.no_time");
});
Check("a booking cannot be paid without a succeeded payment", () =>
{
    var b = NewBooking();
    b.Accept(null, 12m, now);
    b.MarkQuoted(now);
    b.AgreePrice(new Money(85m, "USD"), 12m, null, tomorrowTen, now);
    return Throws(() => b.MarkPaid(false, now), "booking.unpaid");
});
Check("the price must use the booking currency", () =>
{
    var b = NewBooking();
    b.Accept(null, 12m, now);
    return Throws(() => b.AgreePrice(new Money(85m, "KHR"), 12m, null, tomorrowTen, now), "booking.currency");
});
Check("a job cannot start more than an hour early", () =>
{
    var b = FixedBooking(tomorrowTen);
    b.Accept(25m, 12m, now);
    b.MarkPaid(true, now);
    return Throws(() => b.Start(tomorrowTen.Start.AddHours(-2)), "booking.too_early");
});
Check("cancelling needs a reason, and a refused cancel changes nothing", () =>
{
    var b = NewBooking();
    return Throws(() => b.Cancel(" ", false, now), "booking.reason") && b.Status == BookingStatus.Requested;
});
Check("a paid booking cannot be cancelled here", () =>
{
    var b = FixedBooking(tomorrowTen);
    b.Accept(25m, 12m, now);
    b.MarkPaid(true, now);
    return Throws(() => b.Cancel("Changed my mind", false, now), "booking.cancel_after_payment");
});
Check("an unanswered request expires after 2 hours, not before", () =>
{
    var b = NewBooking();
    var early = b.ApplyTimeout(now.AddMinutes(119));
    var late = b.ApplyTimeout(now.AddHours(2));
    return !early && late && b.Status == BookingStatus.Expired;
});
Check("an unpaid hold expires after 15 minutes", () =>
{
    var b = FixedBooking(tomorrowTen);
    b.Accept(25m, 12m, now);
    return !b.ApplyTimeout(now.AddMinutes(14)) && b.ApplyTimeout(now.AddMinutes(15)) && b.Status == BookingStatus.Expired;
});
Check("a finished job is confirmed automatically after 48 hours", () =>
{
    var b = FixedBooking(tomorrowTen);
    b.Accept(25m, 12m, now);
    b.MarkPaid(true, now);
    b.Start(tomorrowTen.Start);
    b.MarkDone(tomorrowTen.End);
    return !b.ApplyTimeout(tomorrowTen.End.AddHours(47)) && b.ApplyTimeout(tomorrowTen.End.AddHours(48)) && b.Status == BookingStatus.Completed;
});
Check("each status change records when it happened", () =>
{
    var b = NewBooking();
    b.Accept(null, 12m, now.AddMinutes(7));
    return b.StatusChangedAt == now.AddMinutes(7);
});
Check("slots are held only in the four paying statuses", () =>
    BookingStateMachine.HoldsSlot(BookingStatus.Paid) && !BookingStateMachine.HoldsSlot(BookingStatus.Requested) && !BookingStateMachine.HoldsSlot(BookingStatus.Completed));
Check("commission: provider rule, then category, then global, then 12%", () =>
    CommissionPolicy.Resolve(8m, 10m, 11m) == 8m && CommissionPolicy.Resolve(null, 10m, 11m) == 10m
    && CommissionPolicy.Resolve(null, null, 11m) == 11m && CommissionPolicy.Resolve(null, null, null) == 12m);

// ---- Quotation ----
QuotationLine[] Lines(string currency = "USD") =>
[
    new(LineKind.Labor, "Labor", 1.5m, new Money(30m, currency)),
    new(LineKind.Material, "Drain pipe", 1m, new Money(30m, currency)),
    new(LineKind.Inspection, "Inspection fee", 1m, new Money(10m, currency)),
];
Quotation NewQuotation() => new(Guid.NewGuid(), now);
Check("a version total is the sum of its lines (85.00)", () => NewQuotation().AddVersion(Lines(), now.AddDays(3), null, now).Total.Amount == 85m);
Check("a new version supersedes the pending one", () =>
{
    var q = NewQuotation();
    var v1 = q.AddVersion(Lines(), now.AddDays(3), null, now);
    var v2 = q.AddVersion(Lines(), now.AddDays(3), "Revised", now);
    return v1.Status == QuotationStatus.Superseded && v2.VersionNo == 2 && v2.Status == QuotationStatus.Pending && v2.SupersedesId == v1.Id;
});
Check("a version can carry the proposed job time", () =>
{
    var v = NewQuotation().AddVersion(Lines(), now.AddDays(3), null, now, tomorrowTen);
    return v.ProposedSlot == tomorrowTen;
});
Check("lines in two currencies are refused", () =>
    Throws(() => NewQuotation().AddVersion([.. Lines(), new QuotationLine(LineKind.Extra, "Fee", 1m, new Money(1m, "KHR"))], now.AddDays(3), null, now), "quotation.currency_mix"));
Check("only the latest pending version can be accepted", () =>
{
    var q = NewQuotation();
    var v1 = q.AddVersion(Lines(), now.AddDays(3), null, now);
    q.AddVersion(Lines(), now.AddDays(3), null, now);
    return Throws(() => q.Accept(v1.Id, now), "quotation.not_pending");
});
Check("an expired quotation cannot be accepted", () =>
{
    var q = NewQuotation();
    var v = q.AddVersion(Lines(), now.AddDays(3), null, now);
    return Throws(() => q.Accept(v.Id, now.AddDays(4)), "quotation.expired");
});
Check("a quotation valid for more than 14 days is refused", () => Throws(() => NewQuotation().AddVersion(Lines(), now.AddDays(15), null, now), "quotation.validity_too_long"));
Check("a quotation needs at least one line", () => Throws(() => NewQuotation().AddVersion([], now.AddDays(3), null, now), "quotation.empty"));
Check("a revision request lets the provider send a new version", () =>
{
    var q = NewQuotation();
    var v1 = q.AddVersion(Lines(), now.AddDays(3), null, now);
    q.RequestRevision(v1.Id);
    var v2 = q.AddVersion(Lines(), now.AddDays(3), "Cheaper pipe", now);
    return v1.Status == QuotationStatus.Superseded && v2.VersionNo == 2;
});
Check("a closed quotation gets no new version", () =>
{
    var q = NewQuotation();
    var v = q.AddVersion(Lines(), now.AddDays(3), null, now);
    q.Accept(v.Id, now);
    return Throws(() => q.AddVersion(Lines(), now.AddDays(3), null, now), "quotation.closed");
});

// ---- Public category list ----
Check("categories fall back to English when the Khmer name is empty", () =>
{
    var categories = new FakeCategoryList([new CategoryRecord(Guid.NewGuid(), "Plumbing", null, BookingType.QuoteBased, 2), new CategoryRecord(Guid.NewGuid(), "Electrical", "[km]", BookingType.QuoteBased, 1)]);
    var list = new ListCategoriesHandler(categories).HandleAsync(new ListCategoriesQuery("km"), CancellationToken.None).Result;
    return list[0].Name == "[km]" && list[1].Name == "Plumbing";
});

MarketplaceChecks.Run(Check, Throws, now);
AuthChecks.Run(Check);
PaymentChecks.Run(Check, Throws, now);
EarningsChecks.Run(Check);
ReviewChecks.Run(Check, now);
StorageChecks.Run(Check);
MoneyChecks.Run(Check, Throws, now);
AlertChecks.Run(Check, Throws, now);
AlertClientChecks.RunClient(Check);
TrustChecks.Run(Check, now);
AccountChecks.Run(Check, now);

Console.WriteLine();
Console.WriteLine($"{passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;


sealed class FakeCategoryList(IReadOnlyList<CategoryRecord> categories) : ICatalogReadStore
{
    public Task<IReadOnlyList<CategoryRecord>> ListActiveCategoriesAsync(CancellationToken ct) => Task.FromResult(categories);
}
