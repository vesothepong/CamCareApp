using CamCare.Application.Abstractions;
using CamCare.Application.Common;
using CamCare.Application.Features.Alerts;
using CamCare.Application.Features.Bookings;
using CamCare.Application.Features.Chat;
using CamCare.Application.Features.Marketplace;
using CamCare.Application.Payments;
using CamCare.Domain;
using CamCare.Domain.Auth;
using CamCare.Domain.Bookings;
using CamCare.Domain.Common;
using CamCare.Domain.Payments;

namespace CamCare.Application.Features.MoneySafety;

/// <summary>What cancelling now would mean for the money. Shown before the customer or provider confirms.</summary>
public sealed record CancellationView(bool Allowed, decimal Refund, decimal ProviderKeeps, string Currency, DateTimeOffset? FreeUntil, string? NotAllowedReason);

/// <param name="SentTo">Where it went, masked. Only the customer sees it.</param>
public sealed record RefundView(Guid Id, decimal Amount, string Currency, RefundState State, DateTimeOffset CreatedAt, DateTimeOffset? SentAt, string? SentTo);

public sealed record RefundAccountView(string BankName, string AccountName, string AccountNumberMasked, DateTimeOffset UpdatedAt);

public sealed record DisputeView(Guid Id, string Reason, bool IsOpen, DisputeDecision? Decision, decimal? RefundAmount, string? ProviderResponse, string? AdminNote, DateTimeOffset CreatedAt, DateTimeOffset? DecidedAt);

/// <summary>The money side of one booking, for its customer and its provider.</summary>
/// <param name="PaidAmount">What the customer paid, when they have.</param>
/// <param name="HeldByCamCare">True while CamCare holds the payment until the job is done.</param>
/// <param name="CanReport">True when the customer can report a problem now.</param>
public sealed record BookingMoneyView(
    decimal? PaidAmount, string Currency, bool HeldByCamCare, CancellationView? Cancellation, bool CanReport,
    IReadOnlyList<RefundView> Refunds, DisputeView? Dispute)
{
    /// <summary>Where a refund still to be sent will go. Null for the provider, and until the customer gives an account.</summary>
    public RefundAccountView? RefundAccount { get; init; }
}

/// <summary>
/// Cancelling paid bookings with a refund, and reporting a problem. CamCare's rules: the customer cancels for free until
/// 3 hours before the job, later the provider keeps 20%; a provider who cancels refunds everything. Refunds are owed to
/// the customer at once and sent by staff, who then mark them sent.
/// </summary>
public sealed class BookingMoneyHandler(
    ICurrentUser user,
    IBookingRepository bookings,
    IPaymentRepository payments,
    IMoneyStore money,
    IExtraWorkRepository extras,
    BookingLifecycleHandler lifecycle,
    BookingChatPoster chat,
    IAuditLog audit,
    IUnitOfWork unitOfWork,
    IAlerts alerts,
    IClock clock)
{
    public const int MaxReasonLength = 2000;

    public async Task<Result<BookingMoneyView>> GetAsync(Guid bookingId, CancellationToken cancellationToken)
    {
        var (failure, booking, userId) = await LoadAsync(bookingId, cancellationToken);
        if (failure is not null)
        {
            return Guard.Fail<BookingMoneyView>(failure);
        }

        var now = clock.UtcNow;
        Guid? paymentId = (await money.ListPaidPaymentsAsync(bookingId, cancellationToken)).Select(p => (Guid?)p.Id).FirstOrDefault();
        var refunds = paymentId is null ? [] : await money.ListRefundsAsync(bookingId, cancellationToken);
        var dispute = await money.FindDisputeForBookingAsync(bookingId, cancellationToken);
        var byProvider = booking!.ProviderId == userId;
        var account = !byProvider && refunds.Any(r => r.State == RefundState.Pending)
            ? await money.FindRefundAccountAsync(booking.CustomerId, cancellationToken)
            : null;

        return Result.Ok(new BookingMoneyView(
            paymentId is null ? null : booking.Total,
            booking.Currency,
            paymentId is not null && booking.Status is BookingStatus.Paid or BookingStatus.InProgress or BookingStatus.AwaitingConfirmation or BookingStatus.Disputed,
            Preview(booking, byProvider, paymentId is not null, now),
            !byProvider && dispute is null && CanReport(booking, now),
            refunds.Select(r => new RefundView(r.Id, r.Amount, r.Currency, r.State, r.CreatedAt, r.SentAt, byProvider ? null : r.SentTo)).ToList(),
            dispute is null ? null : ToView(dispute, byProvider))
        {
            RefundAccount = account is null ? null : new RefundAccountView(account.BankName, account.AccountName, AccountDetails.Mask(account.AccountNumber), account.UpdatedAt),
        });
    }

    /// <summary>The customer says where a refund they are owed should go. It is kept for their next refund too.</summary>
    /// <param name="khqr">The text of their KHQR. When given, the bank, name and number are read from it.</param>
    public async Task<Result<BookingMoneyView>> SaveRefundAccountAsync(Guid bookingId, string? bankName, string? accountName, string? accountNumber, string? khqr, CancellationToken cancellationToken)
    {
        var (failure, booking, userId) = await LoadAsync(bookingId, cancellationToken);
        if (failure is not null)
        {
            return Guard.Fail<BookingMoneyView>(failure);
        }

        if (booking!.CustomerId != userId)
        {
            return Result.Fail<BookingMoneyView>(ErrorKind.Forbidden, "booking.customer_only", "Only the customer can choose where the refund goes.");
        }

        // The number is only asked for when there is something to send.
        if (!(await money.ListRefundsAsync(bookingId, cancellationToken)).Any(r => r.State == RefundState.Pending))
        {
            return Result.Fail<BookingMoneyView>(ErrorKind.Conflict, "refund.nothing_to_send", "There is no refund waiting to be sent for this booking.");
        }

        var (problem, account) = AccountDetails.Check("refund", bankName, accountName, accountNumber, khqr, allowBakongId: true);
        if (problem is not null)
        {
            return Guard.Fail<BookingMoneyView>(problem);
        }

        await money.SaveRefundAccountAsync(userId, account.Bank, account.Name, account.Number, account.Khqr, clock.UtcNow, cancellationToken);
        await audit.RecordAsync(userId, "refund_account.saved", "booking", bookingId, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await GetAsync(bookingId, cancellationToken);
    }

    /// <summary>Cancels any booking: before payment as before, after payment with the refund rules.</summary>
    public async Task<Result<BookingView>> CancelAsync(Guid bookingId, string reason, CancellationToken cancellationToken)
    {
        var (failure, booking, userId) = await LoadAsync(bookingId, cancellationToken);
        if (failure is not null)
        {
            return Guard.Fail<BookingView>(failure);
        }

        if (booking!.Status is not (BookingStatus.Paid or BookingStatus.InProgress))
        {
            return await lifecycle.CancelAsync(bookingId, reason, cancellationToken);
        }

        var paid = await money.ListPaidPaymentsAsync(bookingId, cancellationToken);
        if (paid.Count == 0 || booking.Total is not { } total)
        {
            return Result.Fail<BookingView>(ErrorKind.Conflict, "booking.payment_missing", "This booking has no payment on record. Contact CamCare support.");
        }

        var now = clock.UtcNow;
        var byProvider = booking.ProviderId == userId;
        var split = CancellationTerms.For(total, booking.Currency, booking.ScheduledStart, byProvider, now);
        var commission = booking.CommissionAmount ?? 0m;

        booking.CancelAfterPayment(reason, byProvider, now);
        await CloseExtraAsync(bookingId, now, cancellationToken);

        // The status change is written first, in the transaction the refund and the ledger then join.
        await unitOfWork.CheckpointAsync(cancellationToken);
        await money.AddRefundsAsync(bookingId, paid, split.Refund, booking.Currency,
            byProvider ? "Cancelled by the provider" : "Cancelled by the customer", null, now, cancellationToken);
        await payments.AddLedgerEntriesAsync(
            LedgerEntry.ForCancellation(bookingId, paid[0].Id, booking.CustomerId, booking.ProviderId, total - commission, commission, split, now),
            cancellationToken);

        var note = split.ProviderKeeps > 0
            ? $"Cancelled the booking. Refund: {Format(split.Refund, booking.Currency)}; the provider keeps {Format(split.ProviderKeeps, booking.Currency)} for the late cancellation."
            : $"Cancelled the booking. Full refund: {Format(split.Refund, booking.Currency)}.";
        await chat.NoteAsync(booking, userId, note, null, now, cancellationToken);
        await audit.RecordAsync(userId, byProvider ? "booking.cancelled_by_provider_after_payment" : "booking.cancelled_after_payment", "booking", bookingId, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await chat.PublishAsync(cancellationToken);
        await alerts.BookingAsync(booking, byProvider ? BookingAlert.CancelledByProvider : BookingAlert.CancelledByCustomer, cancellationToken);
        return Result.Ok(BookingView.For(booking, userId));
    }

    /// <summary>The customer reports a problem. The money stays with CamCare until an admin decides.</summary>
    public async Task<Result<BookingMoneyView>> ReportAsync(Guid bookingId, string reason, CancellationToken cancellationToken)
    {
        var (failure, booking, userId) = await LoadAsync(bookingId, cancellationToken);
        if (failure is not null)
        {
            return Guard.Fail<BookingMoneyView>(failure);
        }

        if (booking!.CustomerId != userId)
        {
            return Result.Fail<BookingMoneyView>(ErrorKind.Forbidden, "booking.customer_only", "Only the customer can report a problem.");
        }

        var text = (reason ?? string.Empty).Trim();
        if (text.Length is < 10 or > MaxReasonLength)
        {
            return Result.Fail<BookingMoneyView>(ErrorKind.Validation, "dispute.reason", $"Describe the problem in 10 to {MaxReasonLength} characters.");
        }

        if (await money.FindDisputeForBookingAsync(bookingId, cancellationToken) is not null)
        {
            return Result.Fail<BookingMoneyView>(ErrorKind.Conflict, "dispute.exists", "A problem was already reported for this booking. CamCare will contact you.");
        }

        var now = clock.UtcNow;
        booking.OpenDispute(now);
        await CloseExtraAsync(bookingId, now, cancellationToken);
        await unitOfWork.CheckpointAsync(cancellationToken);
        if (await money.OpenDisputeAsync(bookingId, userId, text, now, cancellationToken) is null)
        {
            return Result.Fail<BookingMoneyView>(ErrorKind.Conflict, "dispute.exists", "A problem was already reported for this booking. CamCare will contact you.");
        }

        await chat.NoteAsync(booking, userId, "Reported a problem with this booking. CamCare holds the payment until it is settled.", null, now, cancellationToken);
        await audit.RecordAsync(userId, "dispute.opened", "booking", bookingId, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await chat.PublishAsync(cancellationToken);
        await alerts.BookingAsync(booking, BookingAlert.ProblemReported, cancellationToken);
        return await GetAsync(bookingId, cancellationToken);
    }

    /// <summary>The provider gives their side of a reported problem, once, for the admin to read.</summary>
    public async Task<Result<BookingMoneyView>> RespondAsync(Guid bookingId, string response, CancellationToken cancellationToken)
    {
        var (failure, booking, userId) = await LoadAsync(bookingId, cancellationToken);
        if (failure is not null)
        {
            return Guard.Fail<BookingMoneyView>(failure);
        }

        if (booking!.ProviderId != userId)
        {
            return Result.Fail<BookingMoneyView>(ErrorKind.Forbidden, "booking.provider_only", "Only the provider of this booking can answer.");
        }

        var text = (response ?? string.Empty).Trim();
        if (text.Length is < 10 or > MaxReasonLength)
        {
            return Result.Fail<BookingMoneyView>(ErrorKind.Validation, "dispute.response", $"Write your answer in 10 to {MaxReasonLength} characters.");
        }

        var dispute = await money.FindDisputeForBookingAsync(bookingId, cancellationToken);
        if (dispute is not { IsOpen: true })
        {
            return Result.Fail<BookingMoneyView>(ErrorKind.Validation, "dispute.not_open", "There is no open problem report on this booking.");
        }

        if (dispute.ProviderResponse is not null)
        {
            return Result.Fail<BookingMoneyView>(ErrorKind.Conflict, "dispute.answered", "You already answered. CamCare will contact you if more is needed.");
        }

        await money.RespondToDisputeAsync(dispute.Id, text, clock.UtcNow, cancellationToken);
        await audit.RecordAsync(userId, "dispute.answered", "booking", bookingId, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await GetAsync(bookingId, cancellationToken);
    }

    /// <summary>The job stops here, so extra work that still waits for an answer is taken back.</summary>
    private async Task CloseExtraAsync(Guid bookingId, DateTimeOffset now, CancellationToken cancellationToken) =>
        (await extras.FindOpenAsync(bookingId, cancellationToken))?.Withdraw(now);

    public static bool CanReport(Booking booking, DateTimeOffset now) => booking.Status switch
    {
        BookingStatus.Paid => booking.ScheduledStart is { } start && now >= start,
        BookingStatus.InProgress or BookingStatus.AwaitingConfirmation => true,
        BookingStatus.Completed => now - booking.StatusChangedAt <= Booking.ReportWindow,
        _ => false,
    };

    internal static string Format(decimal amount, string currency) =>
        currency == "USD" ? "$" + amount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) : amount.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " " + currency;

    private static CancellationView? Preview(Booking booking, bool byProvider, bool paid, DateTimeOffset now)
    {
        if (!paid || booking.Total is not { } total)
        {
            return null;
        }

        var allowed = byProvider ? booking.Status is BookingStatus.Paid or BookingStatus.InProgress : booking.Status == BookingStatus.Paid;
        if (!allowed)
        {
            var reason = booking.Status == BookingStatus.InProgress
                ? "The job has started, so it cannot be cancelled. Report a problem instead."
                : "This booking can no longer be cancelled.";
            return new CancellationView(false, 0, 0, booking.Currency, null, reason);
        }

        var split = CancellationTerms.For(total, booking.Currency, booking.ScheduledStart, byProvider, now);
        return new CancellationView(true, split.Refund, split.ProviderKeeps, booking.Currency, split.FreeUntil, null);
    }

    // The provider sees the admin's note too; both sides see the decision.
    private static DisputeView ToView(DisputeRecord d, bool _) =>
        new(d.Id, d.Reason, d.IsOpen, d.Decision, d.RefundAmount, d.ProviderResponse, d.AdminNote, d.CreatedAt, d.DecidedAt);

    private async Task<(Failure? Failure, Booking? Booking, Guid UserId)> LoadAsync(Guid bookingId, CancellationToken cancellationToken)
    {
        if (Guard.SignedIn(user, out var userId) is { } denied)
        {
            return (denied, null, Guid.Empty);
        }

        var booking = await bookings.FindAsync(bookingId, cancellationToken);
        return booking is null || !booking.IsParticipant(userId)
            ? (new Failure(ErrorKind.NotFound, "booking.not_found", "That booking does not exist."), null, userId)
            : (null, booking, userId);
    }
}

/// <summary>The rules for a bank or wallet account someone gives CamCare to send money to.</summary>
public static class AccountDetails
{
    /// <summary>An account given as a KHQR (its bank, name and number are read from it), or typed in when there is no KHQR.</summary>
    public static (Failure? Problem, (string Bank, string Name, string Number, string? Khqr) Account) Check(
        string prefix, string? bankName, string? accountName, string? accountNumber, string? khqr, bool allowBakongId = false)
    {
        if (string.IsNullOrWhiteSpace(khqr))
        {
            var (problem, typed) = Check(prefix, bankName, accountName, accountNumber, allowBakongId);
            return (problem, (typed.Bank, typed.Name, typed.Number, null));
        }

        var (unreadable, scanned) = KhqrAccount.Read(prefix, khqr);
        if (scanned is null)
        {
            return (unreadable, default);
        }

        var (refused, account) = Check(prefix, scanned.BankName, scanned.AccountName, scanned.Number, allowBakongId: true);
        return (refused, (account.Bank, account.Name, account.Number, scanned.Payload));
    }

    /// <param name="prefix">Starts the error codes: "payout" gives payout.bank, payout.name and payout.number.</param>
    /// <param name="allowBakongId">Also accepts a Bakong ID, such as name@aclb, instead of a number.</param>
    public static (Failure? Problem, (string Bank, string Name, string Number) Account) Check(string prefix, string? bankName, string? accountName, string? accountNumber, bool allowBakongId = false)
    {
        var bank = (bankName ?? string.Empty).Trim();
        var name = (accountName ?? string.Empty).Trim();
        var typed = (accountNumber ?? string.Empty).Trim();
        if (bank.Length is < 2 or > 60)
        {
            return (new Failure(ErrorKind.Validation, prefix + ".bank", "Choose your bank or wallet (for example ABA, Wing or ACLEDA)."), default);
        }

        if (name.Length is < 2 or > 150)
        {
            return (new Failure(ErrorKind.Validation, prefix + ".name", "Give the name on the account, as the bank shows it."), default);
        }

        if (allowBakongId && typed.Contains('@', StringComparison.Ordinal))
        {
            return IsBakongId(typed)
                ? (null, (bank, name, typed))
                : (new Failure(ErrorKind.Validation, prefix + ".number", "That Bakong ID doesn't look right. It looks like name@aclb."), default);
        }

        var number = new string(typed.Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray());
        return number.Length is < 6 or > 30 || !number.All(char.IsLetterOrDigit)
            ? (new Failure(ErrorKind.Validation, prefix + ".number", "Give the account or wallet number: 6 to 30 letters and digits."), default)
            : (null, (bank, name, number));
    }

    /// <summary>Shows only the last 4 characters, like "•••• 1234"; for a Bakong ID the first 2 and the bank, like "so•••@aclb".</summary>
    public static string Mask(string number)
    {
        var at = number.IndexOf('@', StringComparison.Ordinal);
        if (at > 0)
        {
            return number[..Math.Min(2, at)] + "•••" + number[at..];
        }

        return number.Length <= 4 ? number : "•••• " + number[^4..];
    }

    private static bool IsBakongId(string text)
    {
        var parts = text.Split('@');
        return parts.Length == 2 && text.Length <= 50 && parts[0].Length >= 2 && parts[1].Length >= 2
            && parts.All(p => p.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '-'));
    }
}

public sealed record PayoutAccountView(PayoutAccountType Type, string BankName, string AccountName, string AccountNumberMasked, DateTimeOffset UpdatedAt);

public sealed record PayoutBalance(string Currency, decimal Earned, decimal PaidOut, decimal Available)
{
    /// <summary>Earned in the last 7 days: held until the customer can no longer report a problem, then ready to pay out.</summary>
    public decimal Clearing { get; init; }

    /// <summary>
    /// Paid out beyond what is earned now: a job was refunded, or a problem was reported on it, after CamCare paid it out.
    /// Nothing is collected; the next earnings cover it first.
    /// </summary>
    public decimal Owed => Math.Max(0, PaidOut - Earned);
}

public sealed record PayoutHistoryItem(Guid Id, decimal Amount, string Currency, string Reference, DateTimeOffset PaidAt);

public sealed record ProviderPayoutsView(PayoutAccountView? Account, IReadOnlyList<PayoutBalance> Balances, IReadOnlyList<PayoutHistoryItem> History, string Schedule, DateOnly NextPayoutOn);

/// <summary>A provider's payout account, what they can be paid, and what they were paid. CamCare pays out every Monday, for jobs completed more than 7 days before.</summary>
public sealed class ProviderPayoutHandler(ICurrentUser user, IMoneyStore money, IEarningsSource earnings, IUnitOfWork unitOfWork, IClock clock)
{
    public const string Schedule = "Every Monday";

    public async Task<Result<ProviderPayoutsView>> GetAsync(CancellationToken cancellationToken)
    {
        if (user.UserId is not { } providerId || !user.IsInRole(Roles.Provider))
        {
            return Result.Fail<ProviderPayoutsView>(ErrorKind.Forbidden, "auth.provider_required", "Only providers can do this.");
        }

        var account = await money.FindPayoutAccountAsync(providerId, cancellationToken);
        var history = await money.ListPayoutsAsync(providerId, cancellationToken);
        var balances = await PayoutMath.BalancesAsync(providerId, earnings, history, clock.UtcNow, cancellationToken);
        return Result.Ok(new ProviderPayoutsView(
            account is null ? null : new PayoutAccountView(account.Type, account.BankName, account.AccountName, Mask(account.AccountNumber), account.UpdatedAt),
            balances,
            history.Select(h => new PayoutHistoryItem(h.Id, h.Amount, h.Currency, h.Reference, h.PaidAt)).ToList(),
            Schedule,
            NextPayoutDay(clock.UtcNow)));
    }

    /// <summary>The next Monday in Phnom Penh; on a Monday, that same day.</summary>
    public static DateOnly NextPayoutDay(DateTimeOffset now)
    {
        var today = DateOnly.FromDateTime(now.ToOffset(EarningsHandler.Cambodia).DateTime);
        return today.AddDays(((int)DayOfWeek.Monday - (int)today.DayOfWeek + 7) % 7);
    }

    public async Task<Result<ProviderPayoutsView>> SaveAccountAsync(PayoutAccountType type, string? bankName, string? accountName, string? accountNumber, string? khqr, CancellationToken cancellationToken)
    {
        if (user.UserId is not { } providerId || !user.IsInRole(Roles.Provider))
        {
            return Result.Fail<ProviderPayoutsView>(ErrorKind.Forbidden, "auth.provider_required", "Only providers can do this.");
        }

        var (problem, account) = AccountDetails.Check("payout", bankName, accountName, accountNumber, khqr);
        if (problem is not null)
        {
            return Guard.Fail<ProviderPayoutsView>(problem);
        }

        await money.SavePayoutAccountAsync(providerId, type, account.Bank, account.Name, account.Number, account.Khqr, clock.UtcNow, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await GetAsync(cancellationToken);
    }

    /// <summary>Shows only the last 4 characters, like "•••• 1234".</summary>
    public static string Mask(string number) => AccountDetails.Mask(number);
}

public static class PayoutMath
{
    /// <summary>
    /// The same 7 days the customer has to report a problem (<see cref="BookingMoneyHandler.CanReport"/>): once they
    /// have passed, a refund can no longer follow the payout.
    /// </summary>
    public static bool IsReleased(EarningLine line, DateTimeOffset now) =>
        line.ReportableSince is not { } since || now - since > Booking.ReportWindow;

    /// <summary>Per currency: what the provider earned on finished jobs, what was paid out, what is ready to pay, and what is still held.</summary>
    public static async Task<IReadOnlyList<PayoutBalance>> BalancesAsync(Guid providerId, IEarningsSource earnings, IReadOnlyList<PayoutRecord> payouts, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var lines = await earnings.ListAsync(providerId, cancellationToken);
        var finished = lines.Where(l => EarningsHandler.StateOf(l) == EarningState.Earned).ToLookup(l => l.Currency, StringComparer.Ordinal);
        var earned = finished.ToDictionary(g => g.Key, g => g.Sum(l => l.Earnings), StringComparer.Ordinal);
        var released = finished.ToDictionary(g => g.Key, g => g.Where(l => IsReleased(l, now)).Sum(l => l.Earnings), StringComparer.Ordinal);
        var paid = payouts.GroupBy(p => p.Currency, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Sum(p => p.Amount), StringComparer.Ordinal);
        return earned.Keys.Union(paid.Keys).OrderBy(c => c, StringComparer.Ordinal)
            .Select(c =>
            {
                var e = earned.GetValueOrDefault(c);
                var p = paid.GetValueOrDefault(c);
                var available = Math.Max(0, released.GetValueOrDefault(c) - p);
                return new PayoutBalance(c, e, p, available) { Clearing = Math.Max(0, e - p) - available };
            })
            .ToList();
    }
}

public sealed record PayeeView(Guid ProviderId, string BusinessName, string? Phone, PayoutAccountRecord? Account, IReadOnlyList<PayoutBalance> Balances, DateTimeOffset? LastPaidAt)
{
    /// <summary>A KHQR to the provider's account with the first balance ready to pay inside; null when the account can't be paid by KHQR.</summary>
    public string? PayKhqr { get; init; }
}

/// <summary>Everything that needs the admin's hand: refunds to send back, problems to decide, and the weekly payouts.</summary>
public sealed record AdminMoneyView(IReadOnlyList<AdminRefundRow> Refunds, IReadOnlyList<AdminDisputeRow> Disputes, IReadOnlyList<PayeeView> Payouts);

/// <summary>The admin side of the money: send refunds, decide disputes, pay providers. Needs an admin with a second factor.</summary>
public sealed class AdminMoneyHandler(
    ICurrentUser user,
    IBookingRepository bookings,
    IPaymentRepository payments,
    IMoneyStore money,
    IEarningsSource earnings,
    IAuditLog audit,
    IUnitOfWork unitOfWork,
    IAlerts alerts,
    IClock clock)
{
    public async Task<Result<AdminMoneyView>> GetAsync(CancellationToken cancellationToken)
    {
        if (Guard.AdminWithMfa(user, out _) is { } denied)
        {
            return Guard.Fail<AdminMoneyView>(denied);
        }

        var now = clock.UtcNow;
        var refunds = (await money.ListRefundsToSendAsync(cancellationToken))
            .Select(r => r.Account is { } to ? r with { PayKhqr = KhqrTransfer.For(to.Khqr, to.AccountName, to.AccountNumber, r.Amount, r.Currency, now) } : r)
            .ToList();
        var disputes = await money.ListOpenDisputesAsync(cancellationToken);
        var payees = new List<PayeeView>();
        foreach (var payee in await money.ListPayeesAsync(cancellationToken))
        {
            var history = await money.ListPayoutsAsync(payee.ProviderId, cancellationToken);
            var balances = await PayoutMath.BalancesAsync(payee.ProviderId, earnings, history, now, cancellationToken);
            if (balances.Any(b => b.Available > 0))
            {
                var account = await money.FindPayoutAccountAsync(payee.ProviderId, cancellationToken);
                var due = balances.First(b => b.Available > 0);
                payees.Add(new PayeeView(payee.ProviderId, payee.BusinessName, payee.Phone, account, balances, payee.LastPaidAt)
                {
                    PayKhqr = account is null ? null : KhqrTransfer.For(account.Khqr, account.AccountName, account.AccountNumber, due.Available, due.Currency, now),
                });
            }
        }

        return Result.Ok(new AdminMoneyView(refunds, disputes, payees.OrderByDescending(p => p.Balances.Sum(b => b.Available)).ToList()));
    }

    /// <summary>Staff sent a refund back to the customer: record the transfer reference.</summary>
    public async Task<Result<AdminMoneyView>> MarkRefundSentAsync(Guid refundId, string reference, CancellationToken cancellationToken)
    {
        if (Guard.AdminWithMfa(user, out var adminId) is { } denied)
        {
            return Guard.Fail<AdminMoneyView>(denied);
        }

        var checkedReference = CheckReference(reference);
        if (checkedReference is null)
        {
            return Result.Fail<AdminMoneyView>(ErrorKind.Validation, "refund.reference", "Give the transfer reference (3 to 100 characters) from your bank or app.");
        }

        var refund = await money.FindRefundAsync(refundId, cancellationToken);
        if (refund is null)
        {
            return Guard.NotFound<AdminMoneyView>("refund");
        }

        var toCustomer = (await bookings.FindAsync(refund.BookingId, cancellationToken))?.CustomerId;
        var account = toCustomer is { } customerId ? await money.FindRefundAccountAsync(customerId, cancellationToken) : null;
        var sentTo = account is null ? null : $"{account.BankName} {AccountDetails.Mask(account.AccountNumber)}";
        var now = clock.UtcNow;
        await unitOfWork.CheckpointAsync(cancellationToken);
        if (!await money.MarkRefundSentAsync(refundId, checkedReference, sentTo, adminId, now, cancellationToken))
        {
            return Result.Fail<AdminMoneyView>(ErrorKind.Conflict, "refund.already_sent", "This refund was already marked as sent.");
        }

        var payment = await payments.FindAsync(refund.PaymentId, cancellationToken);
        var booking = await bookings.FindAsync(refund.BookingId, cancellationToken);
        if (payment is null || booking is null)
        {
            return Guard.NotFound<AdminMoneyView>("payment");
        }

        payment.RecordRefund(await money.RefundedSoFarAsync(payment.Id, cancellationToken));
        booking.MarkRefunded(now);
        await payments.AddLedgerEntriesAsync(LedgerEntry.ForRefundSent(booking.Id, payment.Id, booking.CustomerId, refund.Amount, refund.Currency, now), cancellationToken);
        await audit.RecordAsync(adminId, "refund.sent", "booking", booking.Id, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await alerts.BookingAsync(booking, BookingAlert.RefundSent, cancellationToken, refund.Amount);
        return await GetAsync(cancellationToken);
    }

    /// <summary>Settles a reported problem: refund all, refund part (the provider keeps the rest), or release the money to the provider.</summary>
    public async Task<Result<AdminMoneyView>> DecideDisputeAsync(Guid disputeId, DisputeDecision decision, decimal? refundAmount, string? note, CancellationToken cancellationToken)
    {
        if (Guard.AdminWithMfa(user, out var adminId) is { } denied)
        {
            return Guard.Fail<AdminMoneyView>(denied);
        }

        var checkedNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (checkedNote is { Length: > 1000 })
        {
            return Result.Fail<AdminMoneyView>(ErrorKind.Validation, "dispute.note", "Keep the note under 1000 characters.");
        }

        var dispute = await money.FindDisputeAsync(disputeId, cancellationToken);
        if (dispute is null)
        {
            return Guard.NotFound<AdminMoneyView>("dispute");
        }

        if (!dispute.IsOpen)
        {
            return Result.Fail<AdminMoneyView>(ErrorKind.Conflict, "dispute.decided", "This problem was already decided.");
        }

        var booking = await bookings.FindAsync(dispute.BookingId, cancellationToken);
        var paid = await money.ListPaidPaymentsAsync(dispute.BookingId, cancellationToken);
        if (booking?.Total is not { } total || paid.Count == 0)
        {
            return Guard.NotFound<AdminMoneyView>("payment");
        }

        decimal? refund = decision switch
        {
            DisputeDecision.Refund => total,
            DisputeDecision.PartialRefund => refundAmount,
            _ => null,
        };

        if (decision == DisputeDecision.PartialRefund && (refund is not > 0 || refund >= total || decimal.Round(refund.Value, 2) != refund))
        {
            return Result.Fail<AdminMoneyView>(ErrorKind.Validation, "dispute.refund_amount",
                $"A part refund must be more than zero and less than the {BookingMoneyHandler.Format(total, booking.Currency)} paid. For everything, choose a full refund.");
        }

        var now = clock.UtcNow;
        booking.ResolveDispute(decision == DisputeDecision.Refund, now);
        await unitOfWork.CheckpointAsync(cancellationToken);
        if (!await money.ResolveDisputeAsync(disputeId, decision, refund, adminId, checkedNote, now, cancellationToken))
        {
            return Result.Fail<AdminMoneyView>(ErrorKind.Conflict, "dispute.decided", "This problem was already decided.");
        }

        if (refund is { } amount)
        {
            var (fromProvider, fromPlatform) = CancellationTerms.ShareOfRefund(amount, total, booking.CommissionAmount ?? 0m, booking.Currency);
            await money.AddRefundsAsync(booking.Id, paid, amount, booking.Currency, "Problem report decided by CamCare", adminId, now, cancellationToken);
            await payments.AddLedgerEntriesAsync(
                LedgerEntry.ForDisputeRefund(booking.Id, paid[0].Id, booking.CustomerId, booking.ProviderId, fromProvider, fromPlatform, booking.Currency, now),
                cancellationToken);
        }

        await audit.RecordAsync(adminId, "dispute." + decision.ToString().ToLowerInvariant(), "booking", booking.Id, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await alerts.BookingAsync(booking, BookingAlert.DisputeDecided, cancellationToken);
        return await GetAsync(cancellationToken);
    }

    /// <summary>Records a payout the admin has sent to the provider's account.</summary>
    public async Task<Result<AdminMoneyView>> PayAsync(Guid providerId, decimal amount, string currency, string reference, CancellationToken cancellationToken)
    {
        if (Guard.AdminWithMfa(user, out var adminId) is { } denied)
        {
            return Guard.Fail<AdminMoneyView>(denied);
        }

        var checkedReference = CheckReference(reference);
        if (checkedReference is null)
        {
            return Result.Fail<AdminMoneyView>(ErrorKind.Validation, "payout.reference", "Give the transfer reference (3 to 100 characters) from your bank or app.");
        }

        var account = await money.FindPayoutAccountAsync(providerId, cancellationToken);
        if (account is null)
        {
            return Result.Fail<AdminMoneyView>(ErrorKind.Validation, "payout.no_account", "This provider has not added a payout account yet.");
        }

        var history = await money.ListPayoutsAsync(providerId, cancellationToken);
        var available = (await PayoutMath.BalancesAsync(providerId, earnings, history, clock.UtcNow, cancellationToken))
            .FirstOrDefault(b => b.Currency == currency)?.Available ?? 0m;
        if (amount <= 0 || decimal.Round(amount, 2) != amount || amount > available)
        {
            return Result.Fail<AdminMoneyView>(ErrorKind.Validation, "payout.amount",
                $"The payout must be more than zero and at most the {BookingMoneyHandler.Format(available, currency)} available.");
        }

        var now = clock.UtcNow;
        await unitOfWork.CheckpointAsync(cancellationToken);
        await money.AddPayoutAsync(providerId, account.Id, amount, currency, checkedReference, adminId, now, cancellationToken);
        await payments.AddLedgerEntriesAsync(LedgerEntry.ForPayout(providerId, amount, currency, now), cancellationToken);
        await audit.RecordAsync(adminId, "payout.paid", "provider", providerId, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await alerts.PayoutAsync(providerId, amount, currency, checkedReference, cancellationToken);
        return await GetAsync(cancellationToken);
    }

    private static string? CheckReference(string? reference)
    {
        var text = (reference ?? string.Empty).Trim();
        return text.Length is < 3 or > 100 ? null : text;
    }
}
