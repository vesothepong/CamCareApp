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
    ProblemReported,

    /// <summary>The customer agreed to the visit time the provider asked for.</summary>
    VisitTimeAccepted,

    /// <summary>The customer said no to it: the old time stays.</summary>
    VisitTimeKept,

    // To the customer
    Accepted,
    Declined,
    Expired,

    /// <summary>The provider's time went to another customer, who paid.</summary>
    TimeTaken,

    /// <summary>The provider chose when they come to look at the problem.</summary>
    VisitBooked,

    /// <summary>The provider asks for another visit time. Nothing changes until the customer accepts.</summary>
    VisitTimeAsked,
    QuotationSent,
    Started,
    Done,
    CancelledByProvider,
    RefundSent,

    // To both
    DisputeDecided,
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
    Task BookingAsync(Booking booking, BookingAlert alert, CancellationToken cancellationToken, decimal? amount = null);

    Task MessageAsync(Guid recipientId, Guid senderId, Guid conversationId, Guid? bookingId, CancellationToken cancellationToken);

    Task PayoutAsync(Guid providerId, decimal amount, string currency, string reference, CancellationToken cancellationToken);

    Task ReportAsync(Guid userId, ReportAlert alert, string bookingCode, Guid bookingId, CancellationToken cancellationToken);
}

/// <summary>For tests and tools that do not send alerts.</summary>
public sealed class NoAlerts : IAlerts
{
    public Task BookingAsync(Booking booking, BookingAlert alert, CancellationToken cancellationToken, decimal? amount = null) => Task.CompletedTask;

    public Task MessageAsync(Guid recipientId, Guid senderId, Guid conversationId, Guid? bookingId, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task PayoutAsync(Guid providerId, decimal amount, string currency, string reference, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task ReportAsync(Guid userId, ReportAlert alert, string bookingCode, Guid bookingId, CancellationToken cancellationToken) => Task.CompletedTask;
}

public sealed class AlertService(INotificationStore store, IUserRepository users, IBookingLabelSource labels, IAlertProblems problems, IClock clock) : IAlerts
{
    /// <summary>A chat sends one alert at a time: no new one while the last is unread and younger than this.</summary>
    public static readonly TimeSpan MessageQuietTime = TimeSpan.FromMinutes(15);

    public async Task BookingAsync(Booking booking, BookingAlert alert, CancellationToken cancellationToken, decimal? amount = null)
    {
        try
        {
            foreach (var recipient in Recipients(booking, alert))
            {
                var kind = Kind(alert);
                if (alert == BookingAlert.Reminder && await store.ExistsAsync(recipient, kind, booking.Id, cancellationToken))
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
                    AskedVisit = booking.ProposedVisitStart,
                    HasVisit = booking.Status == BookingStatus.InspectionScheduled,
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
        BookingAlert.CancelledByCustomer or BookingAlert.CancelledByProvider => "booking_cancelled",
        BookingAlert.ProblemReported => "problem_reported",
        BookingAlert.Accepted => "booking_accepted",
        BookingAlert.Declined => "booking_declined",
        BookingAlert.Expired => "booking_expired",
        BookingAlert.TimeTaken => "booking_declined",
        BookingAlert.VisitBooked => "visit_booked",
        BookingAlert.VisitTimeAsked => "visit_time_asked",
        BookingAlert.VisitTimeAccepted => "visit_time_accepted",
        BookingAlert.VisitTimeKept => "visit_time_kept",
        BookingAlert.QuotationSent => "quotation_received",
        BookingAlert.Started => "job_started",
        BookingAlert.Done => "job_done",
        BookingAlert.RefundSent => "refund_sent",
        _ => "dispute_decided",
    };

    public static IEnumerable<Guid> Recipients(Booking booking, BookingAlert alert) => alert switch
    {
        BookingAlert.Requested or BookingAlert.Reminder or BookingAlert.QuotationAccepted or BookingAlert.RevisionRequested
            or BookingAlert.QuotationDeclined or BookingAlert.Paid or BookingAlert.Confirmed
            or BookingAlert.CancelledByCustomer or BookingAlert.ProblemReported
            or BookingAlert.VisitTimeAccepted or BookingAlert.VisitTimeKept => [booking.ProviderId],
        BookingAlert.DisputeDecided => [booking.CustomerId, booking.ProviderId],
        _ => [booking.CustomerId],
    };

    private static string Money(decimal amount, string currency) =>
        currency == "USD" ? "$" + amount.ToString("0.00", CultureInfo.InvariantCulture) : amount.ToString("#,0", CultureInfo.InvariantCulture) + " " + currency;
}

/// <summary>What an alert can mention. Never the address or a phone number: alerts show on locked screens.</summary>
public sealed record AlertContext(string Service, string Other, string District, DateTimeOffset? When, DateTimeOffset? RespondBy, string? Amount, bool FixedPrice)
{
    /// <summary>The visit time the provider asks for.</summary>
    public DateTimeOffset? AskedVisit { get; init; }

    /// <summary>A visit is booked already, so a new time would move it.</summary>
    public bool HasVisit { get; init; }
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
        var asked = Time(c.AskedVisit, km) ?? "";
        return alert switch
        {
            BookingAlert.Requested => km
                ? ($"សំណើថ្មី៖ {c.Service}", $"{c.District}, {when}។ សូមទទួលយកមុន {by} បើមិនដូច្នោះទេ សំណើនឹងផុតកំណត់។")
                : ($"New request: {c.Service}", $"{c.District}, {when}. Accept by {by}, or it expires."),
            BookingAlert.Reminder => km
                ? ("នៅសល់ 30 នាទីដើម្បីទទួលយក", $"{c.Service} នៅ {c.District}។ សូមទទួលយកមុន {by} បើមិនដូច្នោះទេ សំណើនឹងផុតកំណត់។")
                : ("30 minutes left to accept", $"{c.Service} in {c.District}. Accept by {by}, or the request expires."),
            BookingAlert.QuotationAccepted => km
                ? ($"សម្រង់តម្លៃត្រូវបានទទួលយក៖ {c.Service}", $"{c.Other} បានទទួលយក {amount}។ បន្ទាប់មកពួកគេនឹងបង់ប្រាក់តាម KHQR។")
                : ($"Quotation accepted: {c.Service}", $"{c.Other} accepted {amount}. They pay next with KHQR."),
            BookingAlert.RevisionRequested => km
                ? ($"សូមផ្ញើតម្លៃថ្មី៖ {c.Service}", $"{c.Other} បានស្នើសុំតម្លៃថ្មី។ សូមអានសារក្នុងការជជែក ហើយផ្ញើសម្រង់តម្លៃថ្មី។")
                : ($"New price asked: {c.Service}", $"{c.Other} asked for a new price. Read the chat and send a new quotation."),
            BookingAlert.QuotationDeclined => km
                ? ($"សម្រង់តម្លៃត្រូវបានបដិសេធ៖ {c.Service}", $"{c.Other} បានបដិសេធតម្លៃ ហើយការកក់ត្រូវបានបិទ។")
                : ($"Quotation declined: {c.Service}", $"{c.Other} declined the price and the booking is closed."),
            BookingAlert.Confirmed => km
                ? ($"ការងារត្រូវបានបញ្ជាក់៖ {c.Service}", "ប្រាក់ចំណូលនេះត្រូវបានបន្ថែមទៅការទូទាត់ប្រចាំសប្តាហ៍បន្ទាប់របស់អ្នក។")
                : ($"Job confirmed: {c.Service}", "The earnings are added to your next weekly payout."),
            BookingAlert.Paid => km
                ? ($"បានបង់ប្រាក់៖ {c.Service}", $"ប្រាក់ {amount} ត្រូវបាន CamCare រក្សាទុករហូតដល់ការងាររួចរាល់។ ការងារ៖ {when}។")
                : ($"Paid: {c.Service}", $"{amount} is held by CamCare until the job is done. Job: {when}."),
            BookingAlert.CancelledByCustomer => km
                ? ($"ការកក់ត្រូវបានលុបចោល៖ {c.Service}", $"{c.Other} បានលុបចោលការងារ {when}។")
                : ($"Booking cancelled: {c.Service}", $"{c.Other} cancelled the job ({when})."),
            BookingAlert.ProblemReported => km
                ? ($"មានការរាយការណ៍បញ្ហា៖ {c.Service}", $"{c.Other} បានរាយការណ៍បញ្ហា។ សូមពន្យល់ពីភាគីអ្នកនៅលើទំព័រការកក់។")
                : ($"Problem reported: {c.Service}", $"{c.Other} reported a problem. Give your side on the booking page."),
            BookingAlert.Accepted => km
                ? ($"បានទទួលយក៖ {c.Service}", c.FixedPrice
                    ? $"{c.Other} បានទទួលយក។ សូមបង់ប្រាក់តាម KHQR ក្នុងរយៈពេល 15 នាទី ដើម្បីរក្សាពេល {when}។"
                    : $"{c.Other} បានទទួលយក ហើយនឹងផ្ញើតម្លៃជូនអ្នក។")
                : ($"Accepted: {c.Service}", c.FixedPrice
                    ? $"{c.Other} accepted. Pay within 15 minutes with KHQR to keep {when}."
                    : $"{c.Other} accepted and will send you a price."),
            BookingAlert.Declined => km
                ? ($"សំណើត្រូវបានបដិសេធ៖ {c.Service}", $"{c.Other} មិនអាចទទួលការងារនេះបានទេ។ សូមសាកល្បងអ្នកផ្តល់សេវាផ្សេងទៀតនៅក្នុង CamCare។")
                : ($"Request declined: {c.Service}", $"{c.Other} can't take this job. Try another provider in CamCare."),
            BookingAlert.Expired => km
                ? ($"គ្មានចម្លើយ៖ {c.Service}", $"{c.Other} មិនបានឆ្លើយទាន់ពេល។ មិនមានការគិតប្រាក់ទេ។ សូមមើលអ្នកផ្តល់សេវាស្រដៀងគ្នានៅក្នុង CamCare។")
                : ($"No answer: {c.Service}", $"{c.Other} didn't answer in time. Nothing was charged. See similar providers in CamCare."),
            BookingAlert.TimeTaken => km
                ? ($"ពេលវេលានេះមានគេយកហើយ៖ {c.Service}", $"{c.Other} បានទទួលការកក់ផ្សេងសម្រាប់ {when}។ មិនមានការគិតប្រាក់ទេ។ សូមជ្រើសរើសពេលផ្សេង ឬអ្នកផ្តល់សេវាផ្សេង។")
                : ($"Time taken: {c.Service}", $"{c.Other} took another booking for {when}. Nothing was charged. Choose another time or another provider."),
            BookingAlert.VisitBooked => km
                ? ($"បានកំណត់ពេលមកពិនិត្យ៖ {c.Service}", $"{c.Other} នឹងមកនៅ {when} ដើម្បីពិនិត្យបញ្ហា បន្ទាប់មកផ្ញើតម្លៃជូនអ្នក។ មិនទាន់ត្រូវបង់ប្រាក់ទេ។")
                : ($"Visit booked: {c.Service}", $"{c.Other} comes on {when} to look at the problem, then sends you a price. Nothing to pay yet."),
            BookingAlert.VisitTimeAsked => (km, c.HasVisit) switch
            {
                (true, true) => ($"ស្នើប្តូរពេលមកពិនិត្យ៖ {c.Service}", $"{c.Other} ស្នើប្តូរពី {when} ទៅ {asked}។ ពេលចាស់នៅដដែល រហូតដល់អ្នកយល់ព្រម។ សូមបើកការកក់ដើម្បីឆ្លើយ។"),
                (true, false) => ($"ស្នើពេលមកពិនិត្យ៖ {c.Service}", $"{c.Other} អាចមកនៅ {asked} ជំនួស {when}។ សូមបើកការកក់ដើម្បីឆ្លើយ។"),
                (false, true) => ($"New visit time asked: {c.Service}", $"{c.Other} asks to move the visit from {when} to {asked}. The old time stays until you accept. Open the booking to answer."),
                _ => ($"Visit time asked: {c.Service}", $"{c.Other} can come on {asked} instead of {when}. Open the booking to answer."),
            },
            BookingAlert.VisitTimeAccepted => km
                ? ($"បានយល់ព្រមពេលមកពិនិត្យ៖ {c.Service}", $"{c.Other} បានយល់ព្រម។ ពេលមកពិនិត្យ៖ {when}។")
                : ($"Visit time accepted: {c.Service}", $"{c.Other} accepted. The visit is on {when}."),
            BookingAlert.VisitTimeKept => (km, c.HasVisit) switch
            {
                (true, true) => ($"រក្សាពេលចាស់៖ {c.Service}", $"{c.Other} មិនអាចទទួលពេលថ្មីបានទេ។ ការមកពិនិត្យនៅតែ {when}។"),
                (true, false) => ($"អតិថិជនមិនអាចទទួលពេលនេះ៖ {c.Service}", $"{c.Other} ចង់បាន {when}។ សូមកំណត់ពេលនោះ ឬស្នើពេលផ្សេង។"),
                (false, true) => ($"Old visit time kept: {c.Service}", $"{c.Other} can't do the new time. The visit stays on {when}."),
                _ => ($"Visit time not accepted: {c.Service}", $"{c.Other} wants {when}. Book the visit then, or ask for another time."),
            },
            BookingAlert.QuotationSent => km
                ? ($"សម្រង់តម្លៃថ្មី៖ {amount}", $"{c.Other} បានផ្ញើតម្លៃសម្រាប់ {c.Service}។ សូមទទួលយក ឬស្នើតម្លៃថ្មី។")
                : ($"New quotation: {amount}", $"{c.Other} sent a price for {c.Service}. Accept it or ask for a new price."),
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
