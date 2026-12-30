using CamCare.Application.Features.Marketplace;
using CamCare.Application.Features.MoneySafety;
using CamCare.Application.Payments;
using CamCare.Domain;
using CamCare.Domain.Bookings;
using CamCare.Domain.Common;
using CamCare.Domain.Payments;

/// <summary>Self-checks for money safety: cancellation terms, refund shares, ledger balance, commission on labour, and earnings states.</summary>
internal static class MoneyChecks
{
    public static void Run(Action<string, Func<bool>> check, Func<Action, string, bool> throws, DateTimeOffset now)
    {
        var jobStart = now.AddHours(10);

        // ---- Cancellation terms ----
        var early = CancellationTerms.For(50m, "USD", jobStart, byProvider: false, now);
        check("a customer cancelling more than 3 hours before gets everything back", () => early.Refund == 50m && early.ProviderKeeps == 0m);
        check("free cancellation ends exactly 3 hours before the job", () => early.FreeUntil == jobStart.AddHours(-3));
        var onTheEdge = CancellationTerms.For(50m, "USD", jobStart, false, jobStart.AddHours(-3));
        check("cancelling at the 3-hour mark itself is still free", () => onTheEdge.Refund == 50m);
        var late = CancellationTerms.For(50m, "USD", jobStart, false, jobStart.AddHours(-2));
        check("a late cancellation: the provider keeps 20% ($10.00 of $50.00), the customer gets $40.00", () => late.ProviderKeeps == 10m && late.Refund == 40m);
        var lateOdd = CancellationTerms.For(33m, "USD", jobStart, false, jobStart.AddHours(-1));
        check("a late cancellation of $33.00 rounds the 20% to cents and still adds up", () => lateOdd.ProviderKeeps == 6.60m && lateOdd.Refund + lateOdd.ProviderKeeps == 33m);
        var byProvider = CancellationTerms.For(50m, "USD", jobStart, byProvider: true, jobStart.AddMinutes(-5));
        check("a provider who cancels, even at the last minute, refunds everything", () => byProvider.Refund == 50m && byProvider.ProviderKeeps == 0m);
        check("a provider who never said they are coming: free, also at the last moment", () => CancellationTerms.For(50m, "USD", jobStart, false, jobStart.AddMinutes(-5), unconfirmed: true) is { Refund: 50m, ProviderKeeps: 0m, FreeUntil: null });
        check("a booking with no price cannot be refunded", () => throws(() => CancellationTerms.For(0m, "USD", jobStart, false, now), "refund.amount"));

        // ---- Refund shares ----
        var (fromProvider, fromPlatform) = CancellationTerms.ShareOfRefund(20m, 80m, 6m, "USD");
        check("a $20 part refund of an $80 job with $6 commission takes $1.50 from CamCare and $18.50 from the provider", () => fromPlatform == 1.50m && fromProvider == 18.50m);
        check("a refund larger than what was paid is refused", () => throws(() => CancellationTerms.ShareOfRefund(81m, 80m, 6m, "USD"), "refund.amount"));

        // ---- Ledger ----
        static bool Balanced(IEnumerable<LedgerEntry> lines) =>
            lines.Where(l => l.Direction == LedgerDirection.Debit).Sum(l => l.Amount) == lines.Where(l => l.Direction == LedgerDirection.Credit).Sum(l => l.Amount);
        var booking = Guid.NewGuid();
        var payment = Guid.NewGuid();
        var customer = Guid.NewGuid();
        var provider = Guid.NewGuid();
        var cancellation = LedgerEntry.ForCancellation(booking, payment, customer, provider, 44m, 6m, late, now);
        check("cancellation ledger lines balance", () => Balanced(cancellation));
        check("cancellation ledger: the provider ends with their 20% share", () =>
            cancellation.Where(l => l.AccountType == LedgerAccount.Provider).Sum(l => l.Direction == LedgerDirection.Credit ? l.Amount : -l.Amount) == 10m - 44m);
        check("cancellation ledger: the customer is owed the refund", () =>
            cancellation.Single(l => l.AccountType == LedgerAccount.Customer).Amount == 40m);
        check("a cancellation that does not move exactly what was paid is refused", () => throws(() => LedgerEntry.ForCancellation(booking, payment, customer, provider, 44m, 5m, late, now), "ledger.unbalanced"));
        check("a full refund leaves out the provider's zero share line", () => LedgerEntry.ForCancellation(booking, payment, customer, provider, 44m, 6m, early, now).Count == 3);
        check("dispute refund ledger lines balance", () => Balanced(LedgerEntry.ForDisputeRefund(booking, payment, customer, provider, 18.5m, 1.5m, "USD", now)));
        check("refund-sent ledger lines balance", () => Balanced(LedgerEntry.ForRefundSent(booking, payment, customer, 40m, "USD", now)));
        check("payout ledger lines balance and take the money from the provider", () =>
            LedgerEntry.ForPayout(provider, 57.2m, "USD", now) is var p && Balanced(p) && p.Single(l => l.AccountType == LedgerAccount.Provider).Direction == LedgerDirection.Debit);
        check("a payout of zero is refused", () => throws(() => LedgerEntry.ForPayout(provider, 0m, "USD", now), "payout.amount"));

        // ---- Commission on labour only ----
        var slot = new TimeRange(now.AddDays(1), now.AddDays(1).AddHours(2));
        var quoted = Booking.Request(customer, provider, Guid.NewGuid(), BookingType.QuoteBased, "USD", "[Street]", "Daun Penh", null, "AC install", slot, now);
        quoted.Accept(now);
        quoted.MarkQuoted(now);
        quoted.AgreePrice(new Money(81m, "USD"), 12m, Guid.NewGuid(), slot, now, new Money(40m, "USD"));
        check("extra work joins a job: only its labour carries commission, and rounding never goes above the rate on the whole", () =>
        {
            Booking Job(decimal price)
            {
                var b = Booking.Request(customer, provider, Guid.NewGuid(), BookingType.FixedPrice, "USD", "[Street]", "Daun Penh", null, "Clean", slot, now);
                b.Accept(price, 12m, now);
                b.MarkPaid(true, now);
                b.Start(slot.Start);
                return b;
            }

            var plain = Job(15m);
            var first = plain.AddPaidExtra(new Money(8m, "USD"), new Money(3m, "USD"));
            var odd = Job(10.05m); // 1.206 and 1.206 would both round up to 1.21, but 12% of 20.10 is 2.41
            var second = odd.AddPaidExtra(new Money(10.05m, "USD"), new Money(10.05m, "USD"));
            return first == 0.36m && plain is { Total: 23m, CommissionAmount: 2.16m } && second == 1.20m && odd is { Total: 20.10m, CommissionAmount: 2.41m };
        });
        check("a refund goes back on the payments it came from", () =>
        {
            PaidPayment job = new(Guid.NewGuid(), 15m), extra = new(Guid.NewGuid(), 8m);
            return RefundParts.Split([job, extra], 23m).SequenceEqual([(job.Id, 15m), (extra.Id, 8m)])
                && RefundParts.Split([job, extra], 10m).SequenceEqual([(job.Id, 10m)])
                && RefundParts.Split([job, extra], 18m).SequenceEqual([(job.Id, 15m), (extra.Id, 3m)])
                && RefundParts.Split([job], 15m).SequenceEqual([(job.Id, 15m)]);
        });
        check("commission is 12% of the $40 labour, not of the $81 total ($4.80)", () => quoted.CommissionAmount == 4.80m && quoted.Total == 81m);
        var fixedJob = Booking.Request(customer, provider, Guid.NewGuid(), BookingType.FixedPrice, "USD", "[Street]", "Daun Penh", null, "AC install", slot, now);
        fixedJob.Accept(now);
        fixedJob.AgreeFixedPrice(25m, 12m, now);
        check("a fixed price counts as labour: 12% of $25 is $3.00", () => fixedJob.CommissionAmount == 3.00m);
        var tooBig = Booking.Request(customer, provider, Guid.NewGuid(), BookingType.QuoteBased, "USD", "[Street]", "Daun Penh", null, "AC install", slot, now);
        tooBig.Accept(now);
        tooBig.MarkQuoted(now);
        check("a commission base larger than the total is refused", () => throws(() => tooBig.AgreePrice(new Money(10m, "USD"), 12m, null, slot, now, new Money(11m, "USD")), "booking.commission_base"));

        // ---- Booking moves ----
        Booking Paid()
        {
            var b = Booking.Request(customer, provider, Guid.NewGuid(), BookingType.FixedPrice, "USD", "[Street]", "Daun Penh", null, "AC install", slot, now);
            b.Accept(now);
            b.AgreeFixedPrice(20m, 12m, now);
            b.MarkPaid(true, now);
            return b;
        }

        check("a customer can cancel a paid booking", () => { var b = Paid(); b.CancelAfterPayment("Plans changed", false, now); return b.Status == BookingStatus.Cancelled; });
        check("a customer cannot cancel a job in progress", () =>
        {
            var b = Paid();
            b.Start(slot.Start);
            return throws(() => b.CancelAfterPayment("Too slow", false, slot.Start), "booking.cannot_cancel");
        });
        check("a cancelled booking remembers who cancelled it", () =>
        {
            var c = Paid();
            c.CancelAfterPayment("Plans changed", false, now);
            var p = Paid();
            p.CancelAfterPayment("Part not available", true, now);
            return c.CancelledById == c.CustomerId && p.CancelledById == p.ProviderId && Paid().CancelledById is null;
        });
        check("a provider can cancel a job in progress", () => { var b = Paid(); b.Start(slot.Start); b.CancelAfterPayment("Part not available", true, slot.Start); return b.Status == BookingStatus.Cancelled; });
        check("a cancelled booking becomes refunded once the refund is sent", () => { var b = Paid(); b.CancelAfterPayment("x", false, now); b.MarkRefunded(now); return b.Status == BookingStatus.Refunded; });
        check("'provider did not come' can't be reported before the job time", () => throws(() => Paid().OpenDispute(now), "booking.cannot_report"));
        check("'provider did not come' can be reported once the job time starts", () => { var b = Paid(); b.OpenDispute(slot.Start); return b.Status == BookingStatus.Disputed; });
        check("a problem can be reported within 7 days of completion", () =>
        {
            var b = Paid();
            b.Start(slot.Start); b.MarkDone(slot.End); b.Confirm(slot.End);
            b.OpenDispute(slot.End.AddDays(6));
            return b.Status == BookingStatus.Disputed;
        });
        check("not after 7 days", () =>
        {
            var b = Paid();
            b.Start(slot.Start); b.MarkDone(slot.End); b.Confirm(slot.End);
            return throws(() => b.OpenDispute(slot.End.AddDays(8)), "booking.cannot_report");
        });
        check("a full refund decision ends the dispute as refunded, a release as completed", () =>
        {
            var a = Paid(); a.OpenDispute(slot.Start); a.ResolveDispute(true, slot.Start);
            var b = Paid(); b.OpenDispute(slot.Start); b.ResolveDispute(false, slot.Start);
            return a.Status == BookingStatus.Refunded && b.Status == BookingStatus.Completed;
        });

        // ---- Payment refunds ----
        Payment PaidPayment()
        {
            var p = Payment.StartKhqr(Guid.NewGuid(), new Money(50m, "USD"), "qr", Guid.NewGuid().ToString("N"), now.AddMinutes(15), now);
            p.Succeed("ref-1", 50m, "USD", now);
            return p;
        }

        check("a part refund marks the payment partially refunded", () => { var p = PaidPayment(); p.RecordRefund(40m); return p.Status == PaymentStatus.PartiallyRefunded; });
        check("a full refund marks the payment refunded", () => { var p = PaidPayment(); p.RecordRefund(50m); return p.Status == PaymentStatus.Refunded; });
        check("refunding more than was paid is refused", () => throws(() => PaidPayment().RecordRefund(50.01m), "refund.amount"));

        // ---- Earnings states after refunds ----
        EarningLine Line(BookingStatus status, decimal earnings) => new(Guid.NewGuid(), "CC-1", status, 50m, 0m, earnings, "USD", now);
        check("a late-cancelled booking where the provider kept a share counts as earned", () => EarningsHandler.StateOf(Line(BookingStatus.Cancelled, 10m)) == EarningState.Earned);
        check("a fully refunded booking counts as refunded", () => EarningsHandler.StateOf(Line(BookingStatus.Refunded, 0m)) == EarningState.Refunded);
        check("a completed booking counts as earned", () => EarningsHandler.StateOf(Line(BookingStatus.Completed, 44m)) == EarningState.Earned);
        check("a disputed booking is under review", () => EarningsHandler.StateOf(Line(BookingStatus.Disputed, 44m)) == EarningState.UnderReview);
        check("an account number shows only its last 4 digits", () => ProviderPayoutHandler.Mask("000123456789") == "•••• 6789");

        // ---- Where a refund goes ----
        string? Problem(string? bank, string? name, string? number) => AccountDetails.Check("refund", bank, name, number, allowBakongId: true).Problem?.Code;
        check("a refund account needs a bank, a name and a number", () =>
            Problem("", "Srey Pov", "000123456") == "refund.bank" && Problem("ABA", " ", "000123456") == "refund.name" && Problem("ABA", "Srey Pov", null) == "refund.number");
        check("spaces and dashes in the number are dropped", () => AccountDetails.Check("refund", " ABA ", "Srey Pov", "000 123-456").Account == ("ABA", "Srey Pov", "000123456"));
        check("a Bakong ID is accepted for a refund, not for a payout", () =>
            AccountDetails.Check("refund", "Bakong", "Srey Pov", "srey-pov@aclb", allowBakongId: true).Account.Number == "srey-pov@aclb"
            && AccountDetails.Check("payout", "Bakong", "Srey Pov", "srey_pov@aclb").Problem?.Code == "payout.number");
        check("half a Bakong ID is refused", () => Problem("Bakong", "Srey Pov", "srey_pov@") == "refund.number" && Problem("Bakong", "Srey Pov", "a b@aclb") == "refund.number");
        check("a Bakong ID is masked, keeping the bank", () => AccountDetails.Mask("srey_pov@aclb") == "sr•••@aclb");

        // ---- A refund account read from a KHQR ----
        static string F(string tag, string value) => tag + value.Length.ToString("00", System.Globalization.CultureInfo.InvariantCulture) + value;
        static string Signed(string body) => body + "6304" + Khqr.Crc16(body + "6304").ToString("X4", System.Globalization.CultureInfo.InvariantCulture);
        static string Receive(string account, string extra = "", string kind = "11") =>
            Signed(F("00", "01") + F("01", kind) + account + F("52", "5999") + F("53", "840") + extra + F("58", "KH") + F("59", "SREY POV") + F("60", "Phnom Penh"));
        var person = F("29", F("00", "srey_pov@aclb") + F("01", "000123456") + F("02", "ACLEDA Bank"));
        string? Refused(string text) => KhqrAccount.Read("refund", text).Problem?.Code;
        check("a personal KHQR gives the name, bank and account number", () =>
            KhqrAccount.Read("refund", " " + Receive(person) + "\n").Account is { AccountName: "SREY POV", BankName: "ACLEDA Bank", Number: "000123456" } a && a.Payload == Receive(person));
        check("a KHQR with only a Bakong ID gives that", () => KhqrAccount.Read("refund", Receive(F("29", F("00", "srey_pov@aclb")))).Account is { BankName: "Bakong", Number: "srey_pov@aclb" });
        check("a shop's merchant number is not taken for an account number", () =>
            KhqrAccount.Read("refund", Receive(F("30", F("00", "shop@abaa") + F("01", "1234567") + F("02", "ABA Bank")))).Account is { BankName: "ABA Bank", Number: "shop@abaa" });
        check("two account numbers in one field are not joined into a wrong one", () =>
            KhqrAccount.Read("refund", Receive(F("29", F("00", "khqr_bank@tcab") + F("01", "111222333-444555666") + F("02", "Some Bank")))).Account is { Number: "khqr_bank@tcab" });
        // The examples printed in Bakong's KHQR Content Guideline v1.3.
        check("Bakong's own reusable examples are accepted, although they carry a timestamp", () =>
            KhqrAccount.Read("refund", "00020101021129200016test_bakong@devb5204599953031165802KH5917Lucky Supermarket6010Phnom Penh9917001316339210247786304102F").Account
                is { AccountName: "Lucky Supermarket", Number: "test_bakong@devb" }
            && KhqrAccount.Read("refund", "00020101021129460016devbkhppxxx@devb011000000011120208Dev Bank5204599953031165802KH5910Jonh Smith6010Phnom Penh99170013163392463782863042ACD").Account
                is { BankName: "Dev Bank", AccountName: "Jonh Smith", Number: "0000000111" or "0000001112" });
        check("Bakong's own example with an amount is refused", () =>
            Refused("00020101021229200016test_bakong@devb520459995303116540410005802KH5917Lucky Supermarket6010Phnom Penh9917001316339234555826304D1EB") == "refund.khqr");
        check("a reusable code that expires is refused", () => Refused(Signed(Receive(person)[..^8] + F("99", F("00", "1790000000000") + F("01", "1790000600000")))) == "refund.khqr");
        check("small letters in the check digits are fine", () => Refused(Receive(person)[..^4] + Receive(person)[^4..].ToLowerInvariant()) is null);
        check("a KHQR with an amount, or for one payment, is refused", () =>
            Refused(Receive(person, F("54", "40.00"))) == "refund.khqr" && Refused(Receive(person, kind: "12")) == "refund.khqr");
        check("a changed KHQR, a link, and nonsense are refused without an error", () =>
            Refused(Receive(person).Replace("000123456", "000123457", StringComparison.Ordinal)) == "refund.khqr"
            && Refused("https://example.com/pay") == "refund.khqr" && Refused("000201") == "refund.khqr"
            && Refused(Signed("000201xx99")) == "refund.khqr" && Refused(Receive(F("29", "00zz"))) == "refund.khqr");

        // ---- The amount put into the code staff scan ----
        string? Pay(string? khqr, decimal amount = 10m, string currency = "USD", string number = "000123456", string name = "SREY POV", DateTimeOffset? at = null) =>
            KhqrTransfer.For(khqr, name, number, amount, currency, at ?? now);
        check("a $10 refund makes a valid KHQR for exactly 10.00 USD to the same account and name", () =>
            Khqr.Parse(Pay(Receive(person))!) is var f && Khqr.HasValidCrc(Pay(Receive(person))!)
            && f["01"] == "12" && f["54"] == "10.00" && f["53"] == "840" && f["29"] == Khqr.Parse(Receive(person))["29"] && f["59"] == "SREY POV");
        check("it has started, and expires within a day", () =>
            Khqr.Parse(Khqr.Parse(Pay(Receive(person))!)["99"]) is var t && long.Parse(t["00"], System.Globalization.CultureInfo.InvariantCulture) <= now.ToUnixTimeMilliseconds()
            && long.Parse(t["01"], System.Globalization.CultureInfo.InvariantCulture) is var end && end > now.AddHours(22).ToUnixTimeMilliseconds() && end <= now.AddHours(24).ToUnixTimeMilliseconds());
        check("a shop's KHQR keeps its shop field", () => Khqr.Parse(Pay(Receive(F("30", F("00", "shop@abaa") + F("01", "1234567"))))!).ContainsKey("30"));
        check("a typed Bakong ID also gets a code with the amount; a plain number can't", () =>
            Khqr.Parse(Khqr.Parse(Pay(null, number: "srey_pov@aclb")!)["29"])["00"] == "srey_pov@aclb" && Pay(null) is null);
        check("riel has no decimals; an amount the code can't hold exactly gives no code", () =>
            Khqr.Parse(Pay(Receive(person), 41000m, "KHR")!)["54"] == "41000" && Pay(Receive(person), 10.5m, "KHR") is null && Pay(Receive(person), 0.001m) is null);
        check("a long or Khmer name can't break the code", () =>
            Khqr.HasValidCrc(Pay(Receive(person), name: new string('A', 90))!) && Pay(Receive(person), name: "ស្រី ពៅ") is null);

        // ---- Problems the provider reports ----
        check("the customer's fault: the provider keeps 20%, whatever the time", () => CancellationTerms.CustomersFault(15m, "USD") is { Refund: 12m, ProviderKeeps: 3m, FreeUntil: null });
        check("'can't do it' can be reported as soon as the job is paid; the other two only when the provider can be there", () =>
        {
            var b = Paid();
            var early = ProblemHandler.Options(b, slot.Start.AddHours(-2))!;
            var there = ProblemHandler.Options(b, slot.Start.AddHours(-1))!;
            var after = ProblemHandler.Options(b, slot.Start)!;
            return early.Select(o => o.Allowed).SequenceEqual([true, false, false])
                && there.Select(o => o.Allowed).SequenceEqual([true, true, false])
                && after.All(o => o.Allowed)
                && early.Select(o => o.ProviderKeeps).SequenceEqual([0m, 0m, 4m]) && early.All(o => o.Refund + o.ProviderKeeps == 20m);
        });
        check("too early is refused by the booking itself too", () =>
            throws(() => Paid().OpenProviderReport(true, slot.Start.AddMinutes(-1)), "problem.too_early") && throws(() => Paid().OpenProviderReport(false, slot.Start.AddMinutes(-61)), "problem.too_early"));
        check("once the job is started, all three can be reported", () =>
        {
            var b = Paid();
            b.Start(slot.Start.AddMinutes(-30));
            b.OpenProviderReport(true, slot.Start.AddMinutes(-20));
            return b.Status == BookingStatus.Disputed;
        });
        check("a settled problem ends the job like a cancellation, by the provider only when it was their fault", () =>
        {
            var b = Paid();
            b.OpenProviderReport(false, slot.Start);
            b.CloseProblem(JobSettlement.NotRepairedReason, byProvider: false, slot.Start);
            var c = Paid();
            c.OpenProviderReport(false, slot.Start);
            c.CloseProblem(JobSettlement.ProviderReason, byProvider: true, slot.Start);
            return b is { Status: BookingStatus.Cancelled, CancelledById: null } && c.CancelledById == provider && throws(() => Paid().CloseProblem("x", false, now), "booking.not_disputed");
        });
        check("nothing to report on a job that is not paid or is over", () =>
        {
            var b = Paid();
            b.CancelAfterPayment("Plans changed", false, now);
            return ProblemHandler.Options(b, now) is null;
        });

        // ---- Payout days and money paid out too early ----
        DateOnly Next(int day, int hourUtc) => ProviderPayoutHandler.NextPayoutDay(new DateTimeOffset(2026, 12, day, hourUtc, 0, 0, TimeSpan.Zero));
        check("the next payout is the coming Monday", () => Next(22, 5) == new DateOnly(2026, 12, 28));
        check("on a Monday the payout is today", () => Next(28, 5) == new DateOnly(2026, 12, 28));
        check("Sunday 18:00 UTC is already Monday in Phnom Penh", () => Next(27, 18) == new DateOnly(2026, 12, 28));
        check("Monday 17:00 UTC is already Tuesday there, so the next Monday", () => Next(28, 17) == new DateOnly(2027, 1, 4));
        check("paid out more than earned shows as owed, never as available", () => new PayoutBalance("USD", 10m, 35.2m, 0m).Owed == 25.2m && new PayoutBalance("USD", 40m, 10m, 30m).Owed == 0m);

        // ---- Held while the customer can still report a problem ----
        PayoutBalance Balance(decimal paidOut, params EarningLine[] lines) => PayoutMath.BalancesAsync(Guid.NewGuid(), new FixedEarnings([.. lines]),
            paidOut == 0 ? [] : [new PayoutRecord(Guid.NewGuid(), paidOut, "USD", "ABA 1", now)], now, CancellationToken.None).GetAwaiter().GetResult().Single();
        EarningLine Done(decimal earnings, double daysAgo) => Line(BookingStatus.Completed, earnings) with { ReportableSince = now.AddDays(-daysAgo) };
        check("a job completed today is held, not ready to pay out", () => Balance(0, Done(35.2m, 0)) is { Earned: 35.2m, Available: 0m, Clearing: 35.2m });
        check("at exactly 7 days the customer can still report, so it is still held", () => Balance(0, Done(35.2m, 7)) is { Available: 0m, Clearing: 35.2m });
        check("just after 7 days it is ready to pay out", () => Balance(0, Done(35.2m, 7.001)) is { Available: 35.2m, Clearing: 0m });
        check("a decided report or a late cancellation can no longer change, so it is ready at once", () => Balance(0, Line(BookingStatus.Completed, 20m)) is { Available: 20m, Clearing: 0m });
        check("old and new jobs together: only the old one is ready", () => Balance(10m, Done(50m, 9), Done(35.2m, 2)) is { PaidOut: 10m, Available: 40m, Clearing: 35.2m, Owed: 0m });
        check("money paid out before this rule is counted once", () => Balance(60m, Done(50m, 9), Done(35.2m, 2)) is { Available: 0m, Clearing: 25.2m, Owed: 0m });
    }
}

/// <summary>Refunds, disputes and payouts in memory, with the database's rules (one open dispute per booking, refunds sent once).</summary>
internal sealed class MemMoneyStore(MemMarket market, MemPayments payments, MemUsers? users = null, MemAttachments? attachments = null) : IMoneyStore
{
    public List<(Guid DisputeId, Guid AttachmentId)> Evidence { get; } = [];
    public List<(Guid ProviderId, Guid BookingId, MarkReason Reason, DateTimeOffset At, int Points)> Marks { get; } = [];
    public Dictionary<Guid, (bool Paid, decimal? Amount, string? Note)> Outside { get; } = [];
    public List<RefundRecord> Refunds { get; } = [];
    public List<DisputeRecord> Disputes { get; } = [];
    public Dictionary<Guid, PayoutAccountRecord> Accounts { get; } = [];
    public Dictionary<Guid, RefundAccountRecord> RefundAccounts { get; } = [];
    public List<(Guid ProviderId, PayoutRecord Payout)> Payouts { get; } = [];

    public Task<IReadOnlyList<PaidPayment>> ListPaidPaymentsAsync(Guid bookingId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<PaidPayment>>(market.Payments.Where(p => p.BookingId == bookingId && p.Status is (PaymentStatus.Succeeded or PaymentStatus.PartiallyRefunded or PaymentStatus.Refunded)
                && (p.ExtraWorkId is not { } id || market.Extras.All.Any(e => e.Id == id && e.Status == CamCare.Domain.Bookings.ExtraWorkStatus.Paid)))
            .OrderBy(p => p.ExtraWorkId is not null).ThenBy(p => p.PaidAt).Select(p => new PaidPayment(p.Id, p.Amount)).ToList());

    public Task AddRefundAsync(Guid bookingId, Guid paymentId, decimal amount, string currency, string reason, Guid? decidedBy, DateTimeOffset now, CancellationToken ct)
    {
        Refunds.Add(new RefundRecord(Guid.NewGuid(), bookingId, paymentId, amount, currency, reason, RefundState.Pending, null, now, null));
        return Task.CompletedTask;
    }

    public Task<RefundRecord?> FindRefundAsync(Guid refundId, CancellationToken ct) => Task.FromResult(Refunds.FirstOrDefault(r => r.Id == refundId));

    public Task<IReadOnlyList<RefundRecord>> ListRefundsAsync(Guid bookingId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<RefundRecord>>(Refunds.Where(r => r.BookingId == bookingId).OrderBy(r => r.CreatedAt).ToList());

    public Task<bool> MarkRefundSentAsync(Guid refundId, string reference, string? sentTo, Guid adminId, DateTimeOffset now, CancellationToken ct)
    {
        var i = Refunds.FindIndex(r => r.Id == refundId && r.State == RefundState.Pending);
        if (i < 0)
        {
            return Task.FromResult(false);
        }

        Refunds[i] = Refunds[i] with { State = RefundState.Sent, Reference = reference, SentAt = now, SentTo = sentTo };
        return Task.FromResult(true);
    }

    public Task<RefundAccountRecord?> FindRefundAccountAsync(Guid customerId, CancellationToken ct) => Task.FromResult(RefundAccounts.GetValueOrDefault(customerId));

    public Task SaveRefundAccountAsync(Guid customerId, string bankName, string accountName, string accountNumber, string? khqr, DateTimeOffset now, CancellationToken ct)
    {
        RefundAccounts[customerId] = new RefundAccountRecord(bankName, accountName, accountNumber, now) { Khqr = khqr };
        return Task.CompletedTask;
    }

    public Task<decimal> RefundedSoFarAsync(Guid paymentId, CancellationToken ct) =>
        Task.FromResult(Refunds.Where(r => r.PaymentId == paymentId && r.State == RefundState.Sent).Sum(r => r.Amount));

    public Task<IReadOnlyList<AdminRefundRow>> ListRefundsToSendAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<AdminRefundRow>>(Refunds.Where(r => r.State == RefundState.Pending).OrderBy(r => r.CreatedAt).Select(r =>
        {
            var b = market.Bookings.First(x => x.Id == r.BookingId);
            var u = users?.All.FirstOrDefault(x => x.Id == b.CustomerId);
            return new AdminRefundRow(r.Id, b.Id, b.Code, u?.DisplayName ?? "Customer", u?.Phone, u?.Email, r.Amount, r.Currency, r.Reason,
                market.Payments.FirstOrDefault(p => p.Id == r.PaymentId)?.GatewayRef, r.CreatedAt) { Account = RefundAccounts.GetValueOrDefault(b.CustomerId) };
        }).ToList());

    public Task<Guid?> OpenDisputeAsync(Guid bookingId, Guid openedBy, string reason, DateTimeOffset now, CancellationToken ct)
    {
        if (Disputes.Any(d => d.BookingId == bookingId && d.IsOpen))
        {
            return Task.FromResult<Guid?>(null);
        }

        var d = new DisputeRecord(Guid.NewGuid(), bookingId, openedBy, reason, true, null, null, null, null, null, now, null);
        Disputes.Add(d);
        return Task.FromResult<Guid?>(d.Id);
    }

    public Task<DisputeRecord?> FindDisputeForBookingAsync(Guid bookingId, CancellationToken ct) =>
        Task.FromResult(Disputes.Where(d => d.BookingId == bookingId).OrderByDescending(d => d.CreatedAt).FirstOrDefault());

    public Task<DisputeRecord?> FindDisputeAsync(Guid disputeId, CancellationToken ct) => Task.FromResult(Disputes.FirstOrDefault(d => d.Id == disputeId));

    public Task<bool> RespondToDisputeAsync(Guid disputeId, string response, DateTimeOffset now, CancellationToken ct)
    {
        var i = Disputes.FindIndex(d => d.Id == disputeId && d.IsOpen && d.ProviderResponse is null);
        if (i < 0)
        {
            return Task.FromResult(false);
        }

        Disputes[i] = Disputes[i] with { ProviderResponse = response, ProviderRespondedAt = now };
        return Task.FromResult(true);
    }

    public Task<bool> ResolveDisputeAsync(Guid disputeId, DisputeDecision decision, decimal? refundAmount, Guid decidedBy, string? note, ProblemFault? fault, DateTimeOffset now, CancellationToken ct)
    {
        var i = Disputes.FindIndex(d => d.Id == disputeId && d.IsOpen);
        if (i < 0)
        {
            return Task.FromResult(false);
        }

        Disputes[i] = Disputes[i] with { IsOpen = false, Decision = decision, RefundAmount = refundAmount, AdminNote = note, Fault = fault, DecidedAt = now };
        return Task.FromResult(true);
    }

    public Task<Guid?> OpenProblemAsync(Guid bookingId, Guid providerId, ProblemKind kind, string text, DateTimeOffset answerBy, DateTimeOffset now, CancellationToken ct)
    {
        if (Disputes.Any(d => d.BookingId == bookingId && d.IsOpen))
        {
            return Task.FromResult<Guid?>(null);
        }

        var d = new DisputeRecord(Guid.NewGuid(), bookingId, providerId, text, true, null, null, null, null, null, now, null) { Kind = kind, AnswerBy = answerBy };
        Disputes.Add(d);
        return Task.FromResult<Guid?>(d.Id);
    }

    public Task<bool> AnswerProblemAsync(Guid disputeId, bool agrees, string? text, DateTimeOffset now, CancellationToken ct)
    {
        var i = Disputes.FindIndex(d => d.Id == disputeId && d.IsOpen && d.CustomerAgreed is null);
        if (i < 0)
        {
            return Task.FromResult(false);
        }

        Disputes[i] = Disputes[i] with { CustomerAgreed = agrees, CustomerResponse = text };
        return Task.FromResult(true);
    }

    public Task<IReadOnlyList<Guid>> ListUnansweredNobodyCameAsync(DateTimeOffset now, int limit, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<Guid>>(Disputes.Where(d => d is { IsOpen: true, Kind: ProblemKind.NobodyCame, ProviderResponse: null } && d.AnswerBy <= now).Select(d => d.BookingId).Take(limit).ToList());

    public Task AddEvidenceAsync(Guid disputeId, Guid attachmentId, CancellationToken ct)
    {
        Evidence.Add((disputeId, attachmentId));
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<DisputeEvidence>> ListEvidenceAsync(IReadOnlyCollection<Guid> disputeIds, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<DisputeEvidence>>(Evidence.Where(e => disputeIds.Contains(e.DisputeId))
            .Select(e => (e.DisputeId, Photo: attachments!.All.First(a => a.Id == e.AttachmentId)))
            .Select(e => new DisputeEvidence(e.DisputeId, e.Photo.UploaderId, e.Photo.FileKey)).ToList());

    public Task AddMarkAsync(Guid providerId, Guid bookingId, Guid? disputeId, MarkReason reason, int points, Guid createdBy, DateTimeOffset now, CancellationToken ct)
    {
        if (Marks.All(m => m.BookingId != bookingId))
        {
            Marks.Add((providerId, bookingId, reason, now, points));
        }

        return Task.CompletedTask;
    }

    public Task<bool> HasMarkAsync(Guid bookingId, CancellationToken ct) => Task.FromResult(Marks.Any(m => m.BookingId == bookingId));

    public Task<int> CountMarksAsync(Guid providerId, DateTimeOffset since, CancellationToken ct) => Task.FromResult(Marks.Where(m => m.ProviderId == providerId && m.At >= since).Sum(m => m.Points));

    public Task<bool> AddOutsidePaymentAsync(Guid bookingId, bool paid, decimal? amount, string? note, DateTimeOffset now, CancellationToken ct) =>
        Task.FromResult(Outside.TryAdd(bookingId, (paid, amount, note)));

    public Task<bool> HasOutsidePaymentAnswerAsync(Guid bookingId, CancellationToken ct) => Task.FromResult(Outside.ContainsKey(bookingId));

    public Task<IReadOnlyList<AdminDisputeRow>> ListOpenDisputesAsync(DateTimeOffset now, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<AdminDisputeRow>>(Disputes.Where(d => d.IsOpen && (d.Kind is null || d.CustomerAgreed is not null || d.ProviderResponse is not null || (d.Kind != ProblemKind.NobodyCame && d.AnswerBy <= now))).OrderBy(d => d.CreatedAt).Select(d =>
        {
            var b = market.Bookings.First(x => x.Id == d.BookingId);
            return new AdminDisputeRow(d.Id, b.Id, b.Code, market.Services.FirstOrDefault(s => s.Id == b.ServiceId)?.TitleEn ?? "Service",
                users?.All.FirstOrDefault(u => u.Id == b.CustomerId)?.DisplayName ?? "Customer",
                market.Providers.All.FirstOrDefault(p => p.Id == b.ProviderId)?.BusinessName ?? "Provider",
                b.Total ?? 0m, b.Currency, d.Reason, d.ProviderResponse, d.CreatedAt)
            {
                CustomerId = b.CustomerId, ProviderId = b.ProviderId, Kind = d.Kind, CustomerResponse = d.CustomerResponse,
            };
        }).ToList());

    public Task<PayoutAccountRecord?> FindPayoutAccountAsync(Guid providerId, CancellationToken ct) => Task.FromResult(Accounts.GetValueOrDefault(providerId));

    public Task SavePayoutAccountAsync(Guid providerId, PayoutAccountType type, string bankName, string accountName, string accountNumber, string? khqr, DateTimeOffset now, CancellationToken ct)
    {
        Accounts[providerId] = new PayoutAccountRecord(Accounts.TryGetValue(providerId, out var old) ? old.Id : Guid.NewGuid(), type, bankName, accountName, accountNumber, now) { Khqr = khqr };
        return Task.CompletedTask;
    }

    public Task AddPayoutAsync(Guid providerId, Guid accountId, decimal amount, string currency, string reference, Guid adminId, DateTimeOffset now, CancellationToken ct)
    {
        Payouts.Add((providerId, new PayoutRecord(Guid.NewGuid(), amount, currency, reference, now)));
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<PayoutRecord>> ListPayoutsAsync(Guid providerId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<PayoutRecord>>(Payouts.Where(p => p.ProviderId == providerId).Select(p => p.Payout).OrderByDescending(p => p.PaidAt).ToList());

    public Task<IReadOnlyList<PaidOut>> SumPayoutsAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<PaidOut>>(Payouts.Select(p => new PaidOut(p.ProviderId, p.Payout.Currency, p.Payout.Amount)).ToList());

    public async Task<IReadOnlyDictionary<Guid, PayoutAccountRecord>> FindPayoutAccountsAsync(IReadOnlyCollection<Guid> providerIds, CancellationToken ct)
    {
        var found = new Dictionary<Guid, PayoutAccountRecord>();
        foreach (var id in providerIds)
        {
            if (await FindPayoutAccountAsync(id, ct) is { } account) { found[id] = account; }
        }

        return found;
    }

    public Task<IReadOnlyList<Payee>> ListPayeesAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<Payee>>(payments.Ledger.Where(l => l.AccountType == LedgerAccount.Provider && l.AccountId is not null)
            .Select(l => l.AccountId!.Value).Distinct()
            .Select(id => new Payee(id, market.Providers.All.FirstOrDefault(p => p.Id == id)?.BusinessName ?? "Provider",
                users?.All.FirstOrDefault(u => u.Id == id)?.Phone, Payouts.Where(p => p.ProviderId == id).Select(p => (DateTimeOffset?)p.Payout.PaidAt).Max()))
            .ToList());
}
