using System.Globalization;
using CamCare.Application.Abstractions;
using CamCare.Application.Features.Bookings;
using CamCare.Domain;
using CamCare.Domain.Bookings;
using CamCare.Domain.Scheduling;

namespace CamCare.Application.Features.Alerts;

/// <summary>Something happened to a booking that one side should hear about.</summary>
public enum BookingAlert
{
    // To the provider
    Requested,
    Reminder,
    QuotationAccepted,
    RevisionRequested,
    QuotationDeclined,
    Paid,
    Confirmed,
    CancelledByCustomer,

    /// <summary>The customer asked several providers for a price and paid another one.</summary>
    ChoseAnother,

    ProblemReported,

    /// <summary>The job should have started, or be finished, an hour ago.</summary>
    StartReminder,
    DoneReminder,

    /// <summary>The job is soon and they have not said that they are coming.</summary>
    AskComing,

    /// <summary>The customer says that nobody came; without an answer in 2 hours the money goes back.</summary>
    NobodyCame,

    /// <summary>They did not come: the money goes back and it is 2 marks.</summary>
    NoShowMarks,

    /// <summary>They forgot to start the job, and the customer said that they came.</summary>
    StartedByCustomer,

    /// <summary>The customer paid for the extra work, or wants only the first job.</summary>
    ExtraPaid,
    ExtraDeclined,

    /// <summary>The customer says the provider's report is right, or not.</summary>
    ReportAgreed,
    ReportNotAgreed,

    // To the customer
    Accepted,
    Declined,
    Expired,

    /// <summary>The provider's time went to another customer, who paid.</summary>
    TimeTaken,

    QuotationSent,

    /// <summary>The provider wants another time for the same price.</summary>
    NewTime,

    /// <summary>The provider found another problem during the job and asks a price for it.</summary>
    ExtraAsked,
    Started,
    Done,
    CancelledByProvider,

    /// <summary>The provider says the paid job can't be done; the customer is asked if that is right.</summary>
    ProviderReported,
    RefundSent,

    /// <summary>A day late, nobody started the job or marked it done: was it done?</summary>
    AskIfDone,

    /// <summary>The provider said that they are coming, or an hour before the job still has not.</summary>
    ProviderComing,
    NotConfirmed,

    /// <summary>Half an hour late and the job was not started: did they come?</summary>
    AskIfCame,

    /// <summary>The provider says they came, so an admin decides; or they did not, and everything goes back.</summary>
    SaysTheyCame,
    NoShowRefund,

    // To both
    DisputeDecided,

    /// <summary>The paid job is in 2 hours, or tomorrow morning.</summary>
    JobSoon,

    /// <summary>Nobody said if the job was done, so an admin looks at it.</summary>
    JobToAdmin,
}

/// <summary>
/// Tells people what happened: an alert in the app's inbox, and on Telegram for those who linked it. Called after the
/// change is saved. An alert that cannot be written never fails the action itself.
/// </summary>
/// <summary>Alerts about reports and reviews. None says who reported whom.</summary>
public enum ReportAlert
{
    /// <summary>To the reporter: we have the report.</summary>
    Received,

    /// <summary>To the reported person: an admin warned them.</summary>
    Warning,

    /// <summary>To the reporter: the admin acted on it.</summary>
    ActionTaken,

    /// <summary>To the reporter: the admin found no rule broken.</summary>
    NoAction,

    /// <summary>To a review's author: the review was hidden.</summary>
    ReviewHidden,
}

public interface IAlerts
{
    Task BookingAsync(Booking booking, BookingAlert alert, CancellationToken cancellationToken, decimal? amount = null, DateTimeOffset? newStart = null);

    Task MessageAsync(Guid recipientId, Guid senderId, Guid conversationId, Guid? bookingId, CancellationToken cancellationToken);

    Task PayoutAsync(Guid providerId, decimal amount, string currency, string reference, CancellationToken cancellationToken);

    Task ReportAsync(Guid userId, ReportAlert alert, string bookingCode, Guid bookingId, CancellationToken cancellationToken);

    /// <summary>To a provider: 3 marks paused them for new customers, or an admin has checked and they are shown again.</summary>
    Task ProviderRecordAsync(Guid providerId, bool paused, CancellationToken cancellationToken);
}

/// <summary>For tests and tools that do not send alerts.</summary>
public sealed class NoAlerts : IAlerts
{
    public Task BookingAsync(Booking booking, BookingAlert alert, CancellationToken cancellationToken, decimal? amount = null, DateTimeOffset? newStart = null) => Task.CompletedTask;

    public Task MessageAsync(Guid recipientId, Guid senderId, Guid conversationId, Guid? bookingId, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task PayoutAsync(Guid providerId, decimal amount, string currency, string reference, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task ReportAsync(Guid userId, ReportAlert alert, string bookingCode, Guid bookingId, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task ProviderRecordAsync(Guid providerId, bool paused, CancellationToken cancellationToken) => Task.CompletedTask;
}

public sealed class AlertService(INotificationStore store, IUserRepository users, IBookingLabelSource labels, IAlertProblems problems, IClock clock) : IAlerts
{
    /// <summary>A chat sends one alert at a time: no new one while the last is unread and younger than this.</summary>
    public static readonly TimeSpan MessageQuietTime = TimeSpan.FromMinutes(15);

    public async Task BookingAsync(Booking booking, BookingAlert alert, CancellationToken cancellationToken, decimal? amount = null, DateTimeOffset? newStart = null)
    {
        try
        {
            foreach (var recipient in Recipients(booking, alert))
            {
                var kind = Kind(alert);
                if (alert is BookingAlert.Reminder or BookingAlert.StartReminder or BookingAlert.DoneReminder or BookingAlert.JobSoon
                        or BookingAlert.AskComing or BookingAlert.NotConfirmed or BookingAlert.AskIfCame && await store.ExistsAsync(recipient, kind, booking.Id, cancellationToken))
                {
                    continue;
                }

                var language = (await users.FindByIdAsync(recipient, cancellationToken))?.Language ?? "km";
                var label = (await labels.GetAsync([booking.Id], recipient, language, cancellationToken)).GetValueOrDefault(booking.Id);
                var context = new AlertContext(
                    label?.ServiceTitle ?? booking.Code,
                    label?.OtherPartyName ?? (language == "en" ? "The other side" : "ភាគីម្ខាងទៀត"),
                    booking.AddressDistrict,
                    booking.ScheduledStart,
                    booking.RespondBy,
                    amount is { } a ? Money(a, booking.Currency) : booking.Total is { } t ? Money(t, booking.Currency) : null,
                    booking.BookingType == BookingType.FixedPrice)
                {
                    Kept = alert == BookingAlert.ReportAgreed && amount is { } kept ? Money(kept, booking.Currency) : null,
                    NewStart = newStart,
                    ToProvider = recipient == booking.ProviderId,
                    Confirmed = booking.ProviderConfirmedAt is not null,
                };
                var (title, body) = AlertTexts.ForBooking(alert, language, context);
                await store.AddAsync(new NewNotification(recipient, kind, title, body, booking.Id, null, clock.UtcNow), cancellationToken);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            problems.Report("booking alert " + alert, ex);
        }
    }

    public async Task MessageAsync(Guid recipientId, Guid senderId, Guid conversationId, Guid? bookingId, CancellationToken cancellationToken)
    {
        try
        {
            var now = clock.UtcNow;
            if (await store.RecentUnreadMessageAsync(recipientId, conversationId, now - MessageQuietTime, cancellationToken))
            {
                return;
            }

            var language = (await users.FindByIdAsync(recipientId, cancellationToken))?.Language ?? "km";
            var sender = (await users.FindByIdAsync(senderId, cancellationToken))?.DisplayName;
            var (title, body) = AlertTexts.ForMessage(language, string.IsNullOrWhiteSpace(sender) ? null : sender);
            await store.AddAsync(new NewNotification(recipientId, "message", title, body, bookingId, conversationId, now), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            problems.Report("message alert", ex);
        }
    }

    public async Task PayoutAsync(Guid providerId, decimal amount, string currency, string reference, CancellationToken cancellationToken)
    {
        try
        {
            var language = (await users.FindByIdAsync(providerId, cancellationToken))?.Language ?? "km";
            var (title, body) = AlertTexts.ForPayout(language, Money(amount, currency), reference);
            await store.AddAsync(new NewNotification(providerId, "payout_sent", title, body, null, null, clock.UtcNow), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            problems.Report("payout alert", ex);
        }
    }

    public async Task ReportAsync(Guid userId, ReportAlert alert, string bookingCode, Guid bookingId, CancellationToken cancellationToken)
    {
        try
        {
            var language = (await users.FindByIdAsync(userId, cancellationToken))?.Language ?? "km";
            var (title, body) = AlertTexts.ForReport(alert, language, bookingCode);
            await store.AddAsync(new NewNotification(userId, ReportKind(alert), title, body, bookingId, null, clock.UtcNow), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            problems.Report("report alert " + alert, ex);
        }
    }

    public async Task ProviderRecordAsync(Guid providerId, bool paused, CancellationToken cancellationToken)
    {
        try
        {
            var language = (await users.FindByIdAsync(providerId, cancellationToken))?.Language ?? "km";
            var (title, body) = AlertTexts.ForProviderRecord(language, paused);
            await store.AddAsync(new NewNotification(providerId, paused ? "provider_paused" : "provider_shown", title, body, null, null, clock.UtcNow), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            problems.Report("provider record alert", ex);
        }
    }

    public static string ReportKind(ReportAlert alert) => alert switch
    {
        ReportAlert.Received => "report_received",
        ReportAlert.Warning => "report_warning",
        ReportAlert.ActionTaken => "report_action_taken",
        ReportAlert.NoAction => "report_no_action",
        _ => "review_hidden",
    };

    public static string Kind(BookingAlert alert) => alert switch
    {
        BookingAlert.Requested => "booking_requested",
        BookingAlert.Reminder => "request_reminder",
        BookingAlert.QuotationAccepted => "quotation_accepted",
        BookingAlert.RevisionRequested => "quotation_revision",
        BookingAlert.QuotationDeclined => "quotation_declined",
        BookingAlert.Paid => "booking_paid",
        BookingAlert.Confirmed => "job_confirmed",
        BookingAlert.CancelledByCustomer or BookingAlert.ChoseAnother or BookingAlert.CancelledByProvider => "booking_cancelled",
        BookingAlert.ProblemReported => "problem_reported",
        BookingAlert.StartReminder => "job_start_reminder",
        BookingAlert.DoneReminder => "job_done_reminder",
        BookingAlert.AskIfDone => "job_question",
        BookingAlert.JobToAdmin => "job_checked",
        BookingAlert.JobSoon => "job_soon",
        BookingAlert.AskComing => "job_ask_coming",
        BookingAlert.ProviderComing => "job_coming",
        BookingAlert.NotConfirmed => "job_not_confirmed",
        BookingAlert.AskIfCame => "job_ask_came",
        BookingAlert.NobodyCame => "nobody_came",
        BookingAlert.SaysTheyCame => "nobody_came_denied",
        BookingAlert.NoShowRefund => "no_show_refund",
        BookingAlert.NoShowMarks => "no_show_marks",
        BookingAlert.StartedByCustomer => "job_started_by_customer",
        BookingAlert.Accepted => "booking_accepted",
        BookingAlert.Declined => "booking_declined",
        BookingAlert.Expired => "booking_expired",
        BookingAlert.TimeTaken => "booking_declined",
        BookingAlert.QuotationSent or BookingAlert.NewTime => "quotation_received",
        BookingAlert.ExtraAsked => "extra_asked",
        BookingAlert.ExtraPaid => "extra_paid",
        BookingAlert.ExtraDeclined => "extra_declined",
        BookingAlert.ProviderReported => "provider_report",
        BookingAlert.ReportAgreed => "report_agreed",
        BookingAlert.ReportNotAgreed => "report_not_agreed",
        BookingAlert.Started => "job_started",
        BookingAlert.Done => "job_done",
        BookingAlert.RefundSent => "refund_sent",
        _ => "dispute_decided",
    };

    public static IEnumerable<Guid> Recipients(Booking booking, BookingAlert alert) => alert switch
    {
        BookingAlert.Requested or BookingAlert.Reminder or BookingAlert.QuotationAccepted or BookingAlert.RevisionRequested
            or BookingAlert.QuotationDeclined or BookingAlert.Paid or BookingAlert.Confirmed
            or BookingAlert.CancelledByCustomer or BookingAlert.ChoseAnother or BookingAlert.ProblemReported
            or BookingAlert.ExtraPaid or BookingAlert.ExtraDeclined or BookingAlert.StartReminder or BookingAlert.DoneReminder
            or BookingAlert.AskComing or BookingAlert.NobodyCame or BookingAlert.NoShowMarks or BookingAlert.StartedByCustomer
            or BookingAlert.ReportAgreed or BookingAlert.ReportNotAgreed => [booking.ProviderId],
        BookingAlert.DisputeDecided or BookingAlert.JobToAdmin or BookingAlert.JobSoon => [booking.CustomerId, booking.ProviderId],
        _ => [booking.CustomerId],
    };

    private static string Money(decimal amount, string currency) =>
        currency == "USD" ? "$" + amount.ToString("0.00", CultureInfo.InvariantCulture) : amount.ToString("#,0", CultureInfo.InvariantCulture) + " " + currency;
}

/// <summary>What an alert can mention. Never the address or a phone number: alerts show on locked screens.</summary>
public sealed record AlertContext(string Service, string Other, string District, DateTimeOffset? When, DateTimeOffset? RespondBy, string? Amount, bool FixedPrice)
{
    /// <summary>For a settled report: what the provider keeps, when they keep something.</summary>
    public string? Kept { get; init; }

    /// <summary>For a price: the time it is for, when that is not the one the customer knows.</summary>
    public DateTimeOffset? NewStart { get; init; }

    /// <summary>For an alert to both sides: this one is for the provider.</summary>
    public bool ToProvider { get; init; }

    /// <summary>The provider has already said that they are coming.</summary>
    public bool Confirmed { get; init; }
}

/// <summary>The words of every alert, in English and Khmer.</summary>
public static class AlertTexts
{
    public static (string Title, string? Body) ForBooking(BookingAlert alert, string language, AlertContext c)
    {
        var km = language == "km";
        var when = Time(c.When, km) ?? (km ? "ពេលវេលានឹងព្រមព្រៀងគ្នា" : "time to be agreed");
        var by = Time(c.RespondBy, km) ?? "";
        var amount = c.Amount ?? "";
        var newTime = Time(c.NewStart, km) ?? "";
        return alert switch
        {
            BookingAlert.Requested when !c.FixedPrice => km
                ? ($"មានគេសុំតម្លៃ៖ {c.Service}", $"{c.District}, {when}។ សូមផ្ញើតម្លៃមុន {by} បើមិនដូច្នោះទេ សំណើនឹងផុតកំណត់។")
                : ($"Price asked: {c.Service}", $"{c.District}, {when}. Send a price by {by}, or the request expires."),
            BookingAlert.Requested => km
                ? ($"សំណើថ្មី៖ {c.Service}", $"{c.District}, {when}។ សូមទទួលយកមុន {by} បើមិនដូច្នោះទេ សំណើនឹងផុតកំណត់។")
                : ($"New request: {c.Service}", $"{c.District}, {when}. Accept by {by}, or it expires."),
            BookingAlert.Reminder when !c.FixedPrice => km
                ? ("នៅសល់ 30 នាទីដើម្បីផ្ញើតម្លៃ", $"{c.Service} នៅ {c.District}។ សូមផ្ញើតម្លៃមុន {by} បើមិនដូច្នោះទេ សំណើនឹងផុតកំណត់។")
                : ("30 minutes left to send a price", $"{c.Service} in {c.District}. Send a price by {by}, or the request expires."),
            BookingAlert.Reminder => km
                ? ("នៅសល់ 30 នាទីដើម្បីទទួលយក", $"{c.Service} នៅ {c.District}។ សូមទទួលយកមុន {by} បើមិនដូច្នោះទេ សំណើនឹងផុតកំណត់។")
                : ("30 minutes left to accept", $"{c.Service} in {c.District}. Accept by {by}, or the request expires."),
            BookingAlert.QuotationAccepted => km
                ? ($"តម្លៃត្រូវបានទទួលយក៖ {c.Service}", $"{c.Other} បានទទួលយក {amount}។ សូមរង់ចាំការបង់ប្រាក់ មុនពេលធ្វើដំណើរ។")
                : ($"Price accepted: {c.Service}", $"{c.Other} accepted {amount}. Wait for the payment before you travel."),
            BookingAlert.RevisionRequested => km
                ? ($"សូមផ្ញើតម្លៃថ្មី៖ {c.Service}", $"{c.Other} បានស្នើសុំតម្លៃថ្មី។ សូមអានសារក្នុងការជជែក ហើយផ្ញើតម្លៃថ្មី។")
                : ($"New price asked: {c.Service}", $"{c.Other} asked for a new price. Read the chat and send a new price."),
            BookingAlert.QuotationDeclined => km
                ? ($"តម្លៃត្រូវបានបដិសេធ៖ {c.Service}", $"{c.Other} បានបដិសេធតម្លៃ ហើយការកក់ត្រូវបានបិទ។")
                : ($"Price not accepted: {c.Service}", $"{c.Other} said no to the price and the request is closed."),
            BookingAlert.Confirmed => km
                ? ($"ការងារត្រូវបានបញ្ជាក់៖ {c.Service}", "ប្រាក់ចំណូលនេះត្រូវបានបន្ថែមទៅការទូទាត់ប្រចាំសប្តាហ៍បន្ទាប់របស់អ្នក។")
                : ($"Job confirmed: {c.Service}", "The earnings are added to your next weekly payout."),
            BookingAlert.Paid when c.FixedPrice => km
                ? ($"ការងារថ្មីបានបង់ប្រាក់៖ {c.Service}", $"{when}, {c.District}។ ប្រាក់ {amount} ត្រូវបាន CamCare រក្សាទុករហូតដល់ការងាររួចរាល់។")
                : ($"New paid job: {c.Service}", $"{when}, {c.District}. {amount} is held by CamCare until the job is done."),
            BookingAlert.Paid => km
                ? ($"បានបង់ប្រាក់៖ {c.Service}", $"ប្រាក់ {amount} ត្រូវបាន CamCare រក្សាទុករហូតដល់ការងាររួចរាល់។ ការងារ៖ {when}។")
                : ($"Paid: {c.Service}", $"{amount} is held by CamCare until the job is done. Job: {when}."),
            BookingAlert.CancelledByCustomer => km
                ? ($"ការកក់ត្រូវបានលុបចោល៖ {c.Service}", $"{c.Other} បានលុបចោលការងារ {when}។")
                : ($"Booking cancelled: {c.Service}", $"{c.Other} cancelled the job ({when})."),
            BookingAlert.ChoseAnother => km
                ? ($"អតិថិជនបានជ្រើសរើសអ្នកផ្សេង៖ {c.Service}", $"{c.Other} បានជ្រើសរើសអ្នកផ្តល់សេវាផ្សេង។ អ្នកមិនចាំបាច់ធ្វើអ្វីទេ។")
                : ($"Customer chose someone else: {c.Service}", $"{c.Other} chose another provider for this job. You don't need to do anything."),
            BookingAlert.ProblemReported => km
                ? ($"មានការរាយការណ៍បញ្ហា៖ {c.Service}", $"{c.Other} បានរាយការណ៍បញ្ហា។ សូមពន្យល់ពីភាគីអ្នកនៅលើទំព័រការកក់។")
                : ($"Problem reported: {c.Service}", $"{c.Other} reported a problem. Give your side on the booking page."),
            BookingAlert.ReportAgreed => km
                ? ($"អតិថិជនយល់ព្រម៖ {c.Service}", c.Kept is null ? $"{c.Other} យល់ព្រមជាមួយការរាយការណ៍របស់អ្នក។ ការកក់ត្រូវបានបិទ ដោយគ្មានពិន្ទុអវិជ្ជមាន។" : $"{c.Other} យល់ព្រមជាមួយការរាយការណ៍របស់អ្នក។ អ្នករក្សាទុក {c.Kept}។")
                : ($"Customer agrees: {c.Service}", c.Kept is null ? $"{c.Other} agrees with your report. The booking is closed, with no mark." : $"{c.Other} agrees with your report. You keep {c.Kept}."),
            BookingAlert.ReportNotAgreed => km
                ? ($"អតិថិជនមិនយល់ព្រម៖ {c.Service}", $"{c.Other} មិនយល់ព្រមជាមួយការរាយការណ៍របស់អ្នកទេ។ CamCare អានទាំងពីរភាគី ហើយសម្រេច។")
                : ($"Customer doesn't agree: {c.Service}", $"{c.Other} doesn't agree with your report. CamCare reads both sides and decides."),
            BookingAlert.ProviderReported => km
                ? ($"តើនេះត្រឹមត្រូវទេ? {c.Service}", $"{c.Other} បានរាយការណ៍ថាការងារនេះមិនអាចធ្វើបាន។ សូមបើកការកក់ ហើយប្រាប់យើងថាត្រឹមត្រូវឬអត់។ ប្រាក់របស់អ្នកមានសុវត្ថិភាព។")
                : ($"Is this right? {c.Service}", $"{c.Other} says this job can't be done. Open the booking and tell us if that is right. Your money is safe."),
            BookingAlert.Accepted => km
                ? ($"បានទទួលយក៖ {c.Service}", $"{c.Other} បានទទួលយក។ សូមបង់ប្រាក់តាម KHQR ក្នុងរយៈពេល 15 នាទី ដើម្បីរក្សាពេល {when}។")
                : ($"Accepted: {c.Service}", $"{c.Other} accepted. Pay within 15 minutes with KHQR to keep {when}."),
            BookingAlert.Declined => km
                ? ($"សំណើត្រូវបានបដិសេធ៖ {c.Service}", $"{c.Other} មិនអាចទទួលការងារនេះបានទេ។ សូមសាកល្បងអ្នកផ្តល់សេវាផ្សេងទៀតនៅក្នុង CamCare។")
                : ($"Request declined: {c.Service}", $"{c.Other} can't take this job. Try another provider in CamCare."),
            BookingAlert.Expired => km
                ? ($"គ្មានចម្លើយ៖ {c.Service}", $"{c.Other} មិនបានឆ្លើយទាន់ពេល។ មិនមានការគិតប្រាក់ទេ។ សូមមើលអ្នកផ្តល់សេវាស្រដៀងគ្នានៅក្នុង CamCare។")
                : ($"No answer: {c.Service}", $"{c.Other} didn't answer in time. Nothing was charged. See similar providers in CamCare."),
            BookingAlert.TimeTaken => km
                ? ($"ពេលវេលានេះមានគេយកហើយ៖ {c.Service}", $"{c.Other} បានទទួលការកក់ផ្សេងនៅពេលនោះ។ មិនមានការគិតប្រាក់ទេ។ សូមបើកការកក់ ដើម្បីជ្រើសរើសពេលផ្សេង ឬអ្នកផ្តល់សេវាផ្សេង។")
                : ($"Time taken: {c.Service}", $"{c.Other} took another booking at that time. Nothing was charged. Open the booking to choose another time or another provider."),
            BookingAlert.JobSoon when c is { ToProvider: true, Confirmed: false } => km
                ? ($"តើអ្នកនឹងមកទេ? {c.Service}, {when}", $"ជាមួយ {c.Other} នៅ {c.District}។ សូមបើកការកក់ ហើយចុច «បាទ/ចាស ខ្ញុំនឹងមក»។")
                : ($"Are you coming? {c.Service}, {when}", $"With {c.Other} in {c.District}. Open the booking and tap Yes, I'm coming."),
            BookingAlert.AskComing => km
                ? ($"{c.Other} កំពុងរង់ចាំចម្លើយរបស់អ្នក", $"{c.Service} នៅ {when}។ សូមចុច «បាទ/ចាស ខ្ញុំនឹងមក» បើមិនដូច្នោះទេ អតិថិជនអាចជ្រើសរើសអ្នកផ្សេង។")
                : ($"{c.Other} is waiting for your answer", $"{c.Service} is at {when}. Tap Yes, I'm coming, or the customer can choose someone else."),
            BookingAlert.ProviderComing => km
                ? ($"{c.Other} នឹងមក", $"ពួកគេបានបញ្ជាក់ {c.Service} នៅ {when}។")
                : ($"{c.Other} is coming", $"They confirmed {c.Service} for {when}."),
            BookingAlert.NotConfirmed => km
                ? ($"{c.Other} មិនទាន់បានបញ្ជាក់ទេ", $"{c.Service} នៅ {when}។ អ្នកអាចរង់ចាំបន្ត ឬជ្រើសរើសអ្នកផ្តល់សេវាផ្សេង ហើយទទួលបានប្រាក់វិញទាំងអស់។")
                : ($"{c.Other} hasn't confirmed yet", $"{c.Service} is at {when}. You can keep waiting, or choose another provider and get all your money back."),
            BookingAlert.AskIfCame => km
                ? ($"តើ {c.Other} បានមកហើយឬនៅ?", $"{c.Service} គឺនៅ {when}។ សូមបើកការកក់ ហើយប្រាប់យើង។ ប្រាក់របស់អ្នកមានសុវត្ថិភាពជាមួយ CamCare។")
                : ($"Did {c.Other} come?", $"{c.Service} was at {when}. Open the booking and tell us. Your money is safe with CamCare."),
            BookingAlert.NobodyCame => km
                ? ($"{c.Other} និយាយថាអ្នកមិនបានមក", $"{c.Service}, {when}។ សូមឆ្លើយក្នុងរយៈពេល 2 ម៉ោង បើមិនដូច្នោះទេ អតិថិជននឹងទទួលបានប្រាក់វិញទាំងអស់ ហើយអ្នកនឹងទទួលបាន 2 ពិន្ទុអវិជ្ជមាន។")
                : ($"{c.Other} says you didn't come", $"{c.Service}, {when}. Answer within 2 hours, or the customer gets all the money back and you get 2 marks."),
            BookingAlert.SaysTheyCame => km
                ? ($"{c.Other} និយាយថាពួកគេបានមក", $"CamCare អានទាំងពីរភាគី ហើយសម្រេចអំពី {c.Service}។ ប្រាក់របស់អ្នកមានសុវត្ថិភាព។")
                : ($"{c.Other} says they came", $"CamCare reads both sides and decides about {c.Service}. Your money is safe."),
            BookingAlert.NoShowRefund => km
                ? ($"អ្នកនឹងទទួលបាន {amount} វិញទាំងអស់", $"យើងសូមទោសដែល {c.Other} មិនបានមក។ សូមបើកការកក់ ដើម្បីពិនិត្យថាយើងផ្ញើប្រាក់ទៅណា ហើយស្វែងរកអ្នកផ្តល់សេវាផ្សេង។")
                : ($"You get all {amount} back", $"We're sorry that {c.Other} didn't come. Open the booking to check where we send it and to find another provider."),
            BookingAlert.NoShowMarks => km
                ? ($"2 ពិន្ទុអវិជ្ជមាន៖ {c.Service}", $"អ្នកមិនបានមកជួប {c.Other} ទេ ដូច្នេះអតិថិជនទទួលបានប្រាក់វិញទាំងអស់។ បើមាន 3 ពិន្ទុក្នុង 30 ថ្ងៃ អតិថិជនថ្មីមិនអាចរកឃើញអ្នកទេ។")
                : ($"2 marks: {c.Service}", $"You didn't come to {c.Other}, so the customer gets all the money back. With 3 marks in 30 days, new customers can't find you."),
            BookingAlert.StartedByCustomer => km
                ? ($"ការងារបានចាប់ផ្តើម៖ {c.Service}", $"{c.Other} និយាយថាអ្នកបានមកហើយ។ សូមសម្គាល់ថាការងាររួចរាល់ នៅពេលអ្នកធ្វើចប់។")
                : ($"Job started: {c.Service}", $"{c.Other} said that you came. Mark the job done when you finish."),
            BookingAlert.JobSoon => km
                ? ($"កុំភ្លេច៖ {c.Service}, {when}", $"ជាមួយ {c.Other} នៅ {c.District}។ សូមបើកការកក់ដើម្បីមើលព័ត៌មានលម្អិត។")
                : ($"Coming up: {c.Service}, {when}", $"With {c.Other} in {c.District}. Open the booking for the details."),
            BookingAlert.StartReminder => km
                ? ($"អ្នកយឺតហើយ៖ {c.Service}", $"{c.Other} រង់ចាំអ្នកតាំងពី {when}។ សូមចុច «ចាប់ផ្តើមការងារ» នៅពេលអ្នកទៅដល់ ឬផ្ញើសារទៅអតិថិជន។")
                : ($"You are late: {c.Service}", $"{c.Other} is waiting since {when}. Tap Start the job when you arrive, or write to the customer."),
            BookingAlert.DoneReminder => km
                ? ($"តើ {c.Service} រួចរាល់ហើយឬនៅ?", $"សូមសម្គាល់ថាការងាររួចរាល់ ដើម្បីឱ្យ {c.Other} អាចបញ្ជាក់ ហើយអ្នកទទួលបានប្រាក់។")
                : ($"Is {c.Service} finished?", $"Mark the job done, so {c.Other} can confirm it and you get paid."),
            BookingAlert.AskIfDone => km
                ? ($"តើ {c.Service} រួចរាល់ហើយឬនៅ?", $"ការងារជាមួយ {c.Other} គឺនៅ {when}។ សូមប្រាប់យើងថាវារួចរាល់ឬអត់។ ប្រាក់របស់អ្នកមានសុវត្ថិភាពជាមួយ CamCare។")
                : ($"Was {c.Service} done?", $"The job with {c.Other} was at {when}. Tell us if it was done. Your money is safe with CamCare."),
            BookingAlert.JobToAdmin => km
                ? ($"CamCare កំពុងពិនិត្យ {c.Service}", $"គ្មាននរណាប្រាប់ថាការងារជាមួយ {c.Other} រួចរាល់ឬអត់ទេ ដូច្នេះ CamCare កំពុងពិនិត្យ។ ប្រាក់មានសុវត្ថិភាព។")
                : ($"CamCare is checking {c.Service}", $"Nobody said if the job with {c.Other} was done, so CamCare is looking at it. The money is safe."),
            BookingAlert.NewTime => km
                ? ($"ពេលវេលាថ្មី៖ {newTime}", $"{c.Other} ចង់ប្តូរពេលវេលាសម្រាប់ {c.Service}។ តម្លៃនៅដដែល៖ {amount}។ សូមបើកការជជែក ដើម្បីទទួលយក និងបង់ប្រាក់ ឬបដិសេធ។")
                : ($"New time: {newTime}", $"{c.Other} wants another time for {c.Service}. The price is the same: {amount}. Open the chat to accept and pay, or say no."),
            BookingAlert.QuotationSent when c.NewStart is not null => km
                ? ($"តម្លៃសម្រាប់អ្នក៖ {amount}", $"ពេលវេលាថ្មី៖ {newTime}។ {c.Other} បានផ្ញើតម្លៃសម្រាប់ {c.Service}។ សូមបើកការជជែក ដើម្បីទទួលយក និងបង់ប្រាក់ ឬបដិសេធ។")
                : ($"Price for you: {amount}", $"New time: {newTime}. {c.Other} sent a price for {c.Service}. Open the chat to accept and pay, or say no."),
            BookingAlert.QuotationSent => km
                ? ($"តម្លៃសម្រាប់អ្នក៖ {amount}", $"{c.Other} បានផ្ញើតម្លៃសម្រាប់ {c.Service}។ សូមបើកការជជែក ដើម្បីទទួលយក និងបង់ប្រាក់ ឬបដិសេធ។")
                : ($"Price for you: {amount}", $"{c.Other} sent a price for {c.Service}. Open the chat to accept and pay, or say no."),
            BookingAlert.ExtraAsked => km
                ? ($"ការងារបន្ថែម៖ {amount}", $"{c.Other} បានរកឃើញបញ្ហាមួយទៀតក្នុងពេលធ្វើ {c.Service}។ សូមបើកការជជែក ដើម្បីយល់ព្រម និងបង់ប្រាក់ ឬធ្វើតែការងារដំបូង។")
                : ($"Extra work: {amount}", $"{c.Other} found another problem during {c.Service}. Open the chat to approve and pay, or keep only the first job."),
            BookingAlert.ExtraPaid => km
                ? ($"បានបង់ប្រាក់ការងារបន្ថែម៖ {amount}", $"{c.Other} បានយល់ព្រម និងបង់ប្រាក់។ អ្នកអាចចាប់ផ្តើមការងារបន្ថែមបាន។")
                : ($"Extra work paid: {amount}", $"{c.Other} approved and paid it. You can start the extra work."),
            BookingAlert.ExtraDeclined => km
                ? ("គ្មានការងារបន្ថែម", $"{c.Other} ចង់បានតែការងារដំបូង។ សូមបញ្ចប់ {c.Service} តាមការព្រមព្រៀង។")
                : ("No extra work", $"{c.Other} wants only the first job. Finish {c.Service} as agreed."),
            BookingAlert.Started => km
                ? ($"ការងារបានចាប់ផ្តើម៖ {c.Service}", $"{c.Other} បានចាប់ផ្តើមការងារហើយ។")
                : ($"Job started: {c.Service}", $"{c.Other} has started the job."),
            BookingAlert.Done => km
                ? ("ការងាររួចរាល់៖ សូមបញ្ជាក់", $"{c.Other} បានបញ្ចប់ {c.Service}។ សូមបញ្ជាក់ប្រសិនបើអ្នកពេញចិត្ត ឬរាយការណ៍បញ្ហា។ វានឹងបញ្ជាក់ដោយស្វ័យប្រវត្តិក្រោយ 48 ម៉ោង។")
                : ("Job done: please confirm", $"{c.Other} finished {c.Service}. Confirm if you're happy, or report a problem. It confirms by itself after 48 hours."),
            BookingAlert.CancelledByProvider => km
                ? ($"ការកក់ត្រូវបានលុបចោល៖ {c.Service}", $"{c.Other} បានលុបចោល។ ប្រសិនបើអ្នកបានបង់ប្រាក់ អ្នកនឹងទទួលបានប្រាក់វិញទាំងស្រុង៖ សូមបើកការកក់ ដើម្បីពិនិត្យគណនីទទួលប្រាក់។")
                : ($"Booking cancelled: {c.Service}", $"{c.Other} cancelled. If you paid, you get everything back: open the booking to check where we send it."),
            BookingAlert.RefundSent => km
                ? ($"បានផ្ទេរប្រាក់សងវិញ៖ {amount}", "CamCare បានផ្ទេរប្រាក់ជូនអ្នកវិញហើយ។ សូមបើកការកក់ ដើម្បីមើលព័ត៌មានលម្អិត។")
                : ($"Refund sent: {amount}", "CamCare sent your money back. Open the booking to see the details."),
            _ => km
                ? ($"បញ្ហាត្រូវបានសម្រេច៖ {c.Service}", "CamCare បានសម្រេចរួចហើយ។ សូមមើលព័ត៌មាននៅលើទំព័រការកក់។")
                : ($"Problem decided: {c.Service}", "CamCare made a decision. See the booking for details."),
        };
    }

    public static (string Title, string? Body) ForMessage(string language, string? sender) => language == "km"
        ? (sender is null ? "សារថ្មី" : $"សារថ្មីពី {sender}", "សូមបើក CamCare ដើម្បីអាន និងឆ្លើយតប។")
        : (sender is null ? "New message" : $"New message from {sender}", "Open CamCare to read and reply.");

    public static (string Title, string? Body) ForReport(ReportAlert alert, string language, string code) => (alert, language == "km") switch
    {
        (ReportAlert.Received, true) => ("បានទទួលរបាយការណ៍", $"យើងនឹងពិនិត្យរបាយការណ៍របស់អ្នកអំពីការកក់ {code} ហើយនឹងប្រាប់អ្នកពេលរួចរាល់។ ប្រសិនបើអ្នកមានគ្រោះថ្នាក់ សូមហៅលេខ 117 ជាមុនសិន។"),
        (ReportAlert.Received, false) => ("Report received", $"We will look at your report about booking {code} and tell you when we have finished. If you are in danger, call 117 first."),
        (ReportAlert.Warning, true) => ("ការព្រមានពី CamCare", $"យើងបានទទួលរបាយការណ៍អំពីការកក់ {code}។ សូមគោរពច្បាប់របស់ CamCare៖ មកទាន់ពេល គោរពគ្នា និងបង់ប្រាក់តាមកម្មវិធី។ ប្រសិនបើមានរបាយការណ៍ម្តងទៀត គណនីរបស់អ្នកអាចត្រូវបានផ្អាក។"),
        (ReportAlert.Warning, false) => ("A warning from CamCare", $"We received a report about booking {code}. Please follow CamCare's rules: be on time, be respectful and keep payments in the app. Another report may lead to your account being suspended."),
        (ReportAlert.ActionTaken, true) => ("យើងបានចាត់វិធានការលើរបាយការណ៍របស់អ្នក", $"សូមអរគុណសម្រាប់ការរាយការណ៍អំពីការកក់ {code}។ យើងបានពិនិត្យ និងចាត់វិធានការរួចហើយ។"),
        (ReportAlert.ActionTaken, false) => ("We acted on your report", $"Thank you for reporting booking {code}. We looked into it and took action."),
        (ReportAlert.NoAction, true) => ("យើងបានពិនិត្យរបាយការណ៍របស់អ្នក", $"សូមអរគុណសម្រាប់ការរាយការណ៍អំពីការកក់ {code}។ យើងបានពិនិត្យ ហើយលើកនេះមិនឃើញមានការបំពានច្បាប់ទេ។"),
        (ReportAlert.NoAction, false) => ("We reviewed your report", $"Thank you for reporting booking {code}. We looked into it and found no rule was broken this time."),
        (_, true) => ("ការវាយតម្លៃរបស់អ្នកត្រូវបានលាក់", $"ការវាយតម្លៃរបស់អ្នកសម្រាប់ការកក់ {code} បំពានច្បាប់វាយតម្លៃរបស់ CamCare ដូច្នេះវាលែងបង្ហាញទៀតហើយ។"),
        (_, false) => ("Your review was hidden", $"Your review for booking {code} broke CamCare's review rules, so it is no longer shown."),
    };

    public static (string Title, string? Body) ForPayout(string language, string amount, string reference) => language == "km"
        ? ($"បានផ្ទេរប្រាក់៖ {amount}", $"CamCare បានផ្ទេរប្រាក់ចំណូលរបស់អ្នក។ លេខយោង {reference}។")
        : ($"Payout sent: {amount}", $"CamCare sent your earnings. Reference {reference}.");

    public static (string Title, string? Body) ForProviderRecord(string language, bool paused) => (language == "km", paused) switch
    {
        (true, true) => ("អតិថិជនថ្មីមិនអាចរកឃើញអ្នកជាបណ្តោះអាសន្ន", "អ្នកមានពិន្ទុអវិជ្ជមាន 3 ក្នុងរយៈពេល 30 ថ្ងៃ។ CamCare នឹងពិនិត្យ។ ការងារដែលអ្នកមានរួចហើយនៅបន្តធម្មតា។"),
        (true, false) => ("អតិថិជនថ្មីអាចរកឃើញអ្នកវិញហើយ", "CamCare បានពិនិត្យកំណត់ត្រារបស់អ្នក។ អរគុណដែលបានរង់ចាំ។"),
        (false, true) => ("New customers can't find you for now", "You have 3 marks in 30 days. CamCare will look at it. The jobs you already have go on as normal."),
        (false, false) => ("New customers can find you again", "CamCare has checked your record. Thank you for waiting."),
    };

    /// <summary>"Tue 23 Dec, 9:00 AM" in English, "23/12 ម៉ោង 9:00 AM" in Khmer, in Cambodia time.</summary>
    public static string? Time(DateTimeOffset? moment, bool khmer)
    {
        if (moment is not { } m)
        {
            return null;
        }

        var local = CambodiaTime.ToLocal(m);
        return khmer
            ? local.ToString("dd/MM", CultureInfo.InvariantCulture) + " ម៉ោង " + local.ToString("h:mm tt", CultureInfo.InvariantCulture)
            : local.ToString("ddd d MMM, h:mm tt", CultureInfo.InvariantCulture);
    }
}
