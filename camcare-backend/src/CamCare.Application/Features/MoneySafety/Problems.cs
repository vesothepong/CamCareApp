using CamCare.Application.Abstractions;
using CamCare.Application.Common;
using CamCare.Application.Features.Alerts;
using CamCare.Application.Features.Chat;
using CamCare.Application.Features.Marketplace;
using CamCare.Domain;
using CamCare.Domain.Bookings;
using CamCare.Domain.Messaging;
using CamCare.Domain.Payments;

namespace CamCare.Application.Features.MoneySafety;

/// <summary>What went wrong with a paid job: the first three are what a provider can report instead of cancelling, the last is the customer's.</summary>
public enum ProblemKind
{
    /// <summary>They cannot do it: the customer gets everything back at once, and it is a mark on the provider's record.</summary>
    CantDo,

    /// <summary>Nobody's fault, if the customer agrees: everything back, no mark.</summary>
    CantRepair,

    /// <summary>The customer is not home or refuses the work: the provider keeps 20%, if the customer agrees.</summary>
    CustomerAbsent,

    /// <summary>The customer says that nobody came, and the provider is asked. Everything back and two marks, unless they came.</summary>
    NobodyCame,
}

/// <summary>Whose fault it was: decides the money and the mark.</summary>
public enum ProblemFault { Provider, Nobody, Customer }

/// <summary>One choice on the provider's form: whether it can be chosen now, and what it does with the money.</summary>
public sealed record ProblemOption(ProblemKind Kind, bool Allowed, decimal Refund, decimal ProviderKeeps, DateTimeOffset? From, int Marks);

/// <summary>Moves the money and closes the booking when a paid job ends without being done.</summary>
public sealed class JobSettlement(IMoneyStore money, IPaymentRepository payments, Trust.ProviderMarks marks)
{
    public const string NotRepairedReason = "It could not be repaired.";
    public const string AbsentReason = "The customer was not home or said no.";
    public const string ProviderReason = "The provider did not do the job.";
    public const string NobodyCameReason = "The provider did not come.";

    /// <summary>The refund that is owed now, and the ledger lines that take it out of the earning and the commission.</summary>
    public async Task RefundAsync(Booking booking, IReadOnlyList<PaidPayment> paid, CancellationSplit split, string reason, Guid? decidedBy, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var total = split.Refund + split.ProviderKeeps;
        var commission = booking.CommissionAmount ?? 0m;
        await money.AddRefundsAsync(booking.Id, paid, split.Refund, booking.Currency, reason, decidedBy, now, cancellationToken);
        await payments.AddLedgerEntriesAsync(
            LedgerEntry.ForCancellation(booking.Id, paid[0].Id, booking.CustomerId, booking.ProviderId, total - commission, commission, split, now),
            cancellationToken);
    }

    public static CancellationSplit SplitFor(Booking booking, ProblemFault fault) =>
        fault == ProblemFault.Customer
            ? CancellationTerms.CustomersFault(booking.Total ?? 0m, booking.Currency)
            : new CancellationSplit(booking.Total ?? 0m, 0m, booking.Currency, null);

    /// <summary>Settles a problem one side was asked about. The caller opened the transaction and saves it. False when someone settled it first.</summary>
    public async Task<bool> SettleAsync(Booking booking, DisputeRecord problem, ProblemFault fault, Guid decidedBy, string? note, IUnitOfWork unitOfWork, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var paid = await money.ListPaidPaymentsAsync(booking.Id, cancellationToken);
        var split = SplitFor(booking, fault);
        var nobodyCame = problem.Kind == ProblemKind.NobodyCame;
        booking.CloseProblem(
            fault switch { ProblemFault.Provider when nobodyCame => NobodyCameReason, ProblemFault.Provider => ProviderReason, ProblemFault.Customer => AbsentReason, _ => NotRepairedReason },
            byProvider: fault == ProblemFault.Provider,
            now);
        await unitOfWork.CheckpointAsync(cancellationToken);
        if (paid.Count == 0
            || !await money.ResolveDisputeAsync(problem.Id, split.ProviderKeeps > 0 ? DisputeDecision.PartialRefund : DisputeDecision.Refund, split.Refund, decidedBy, note, fault, now, cancellationToken))
        {
            return false;
        }

        await RefundAsync(booking, paid, split, nobodyCame ? "The provider did not come" : "Problem reported by the provider", decidedBy, now, cancellationToken);
        if (fault == ProblemFault.Provider)
        {
            await marks.AddAsync(booking, problem.Id, nobodyCame ? MarkReason.NoShow : MarkReason.Decided, decidedBy, now, cancellationToken, nobodyCame ? Trust.ProviderMarks.NoShowPoints : 1);
        }

        return true;
    }
}

/// <summary>
/// After the payment a provider cannot cancel: they report what is wrong, and the customer is asked if it is right.
/// "I can't do this job" needs no question: the customer gets everything back at once. When the customer doesn't agree, or
/// doesn't answer within 24 hours, an admin decides (<see cref="AdminMoneyHandler.DecideFaultAsync"/>).
/// </summary>
public sealed partial class ProblemHandler(
    ICurrentUser user,
    IBookingRepository bookings,
    IMoneyStore money,
    IExtraWorkRepository extras,
    IAttachmentRepository attachments,
    IFileStorage storage,
    JobSettlement settlement,
    Trust.ProviderMarks marks,
    BookingMoneyHandler views,
    BookingChatPoster chat,
    IAuditLog audit,
    IUnitOfWork unitOfWork,
    IAlerts alerts,
    IClock clock)
{
    public const int MinText = 10;
    public const int MaxText = 2000;

    /// <summary>How long the customer is asked before an admin looks at it.</summary>
    public static readonly TimeSpan AnswerTime = TimeSpan.FromHours(24);

    /// <summary>The choices on the provider's form. Null when the job is not paid, or already over.</summary>
    public static IReadOnlyList<ProblemOption>? Options(Booking booking, DateTimeOffset now)
    {
        if (booking.Status is not (BookingStatus.Paid or BookingStatus.InProgress))
        {
            return null;
        }

        ProblemOption Option(ProblemKind kind, ProblemFault fault)
        {
            var split = JobSettlement.SplitFor(booking, fault);
            var from = kind == ProblemKind.CantDo ? null : booking.ReportableFrom(kind == ProblemKind.CustomerAbsent);
            return new ProblemOption(kind, from is null || now >= from, split.Refund, split.ProviderKeeps, from, kind == ProblemKind.CantDo ? MarksForCantDo(booking, now) : 0);
        }

        return [Option(ProblemKind.CantDo, ProblemFault.Provider), Option(ProblemKind.CantRepair, ProblemFault.Nobody), Option(ProblemKind.CustomerAbsent, ProblemFault.Customer)];
    }

    /// <summary>Saying it before the job's time lets the customer find someone else; afterwards it is the same as not coming.</summary>
    private static int MarksForCantDo(Booking booking, DateTimeOffset now) =>
        booking.Status == BookingStatus.Paid && now >= booking.ScheduledStart ? Trust.ProviderMarks.NoShowPoints : 1;

    public static ProblemFault FaultOf(ProblemKind kind) => kind switch
    {
        ProblemKind.CantDo or ProblemKind.NobodyCame => ProblemFault.Provider,
        ProblemKind.CantRepair => ProblemFault.Nobody,
        _ => ProblemFault.Customer,
    };

    public async Task<Result<BookingMoneyView>> ReportAsync(Guid bookingId, ProblemKind kind, string? text, byte[]? photo, CancellationToken cancellationToken)
    {
        var (failure, booking, userId) = await LoadAsync(bookingId, cancellationToken);
        if (failure is not null)
        {
            return Guard.Fail<BookingMoneyView>(failure);
        }

        if (booking!.ProviderId != userId)
        {
            return Result.Fail<BookingMoneyView>(ErrorKind.Forbidden, "booking.provider_only", "Only the provider of this booking can report this.");
        }

        var words = (text ?? string.Empty).Trim();
        if (words.Length is < MinText or > MaxText)
        {
            return Result.Fail<BookingMoneyView>(ErrorKind.Validation, "problem.text", $"Say what happened in {MinText} to {MaxText} characters.");
        }

        var paid = await money.ListPaidPaymentsAsync(bookingId, cancellationToken);
        if (paid.Count == 0 || booking.Total is null)
        {
            return Result.Fail<BookingMoneyView>(ErrorKind.Conflict, "booking.payment_missing", "This booking has no payment on record. Contact CamCare support.");
        }

        var now = clock.UtcNow;
        if (kind == ProblemKind.CantDo)
        {
            var count = MarksForCantDo(booking, now);
            booking.CancelAfterPayment(words, byProvider: true, now);
            await CloseExtraAsync(bookingId, now, cancellationToken);
            await unitOfWork.CheckpointAsync(cancellationToken);
            var split = JobSettlement.SplitFor(booking, ProblemFault.Provider);
            await settlement.RefundAsync(booking, paid, split, "The provider can't do the job", null, now, cancellationToken);
            await marks.AddAsync(booking, null, MarkReason.CantDo, userId, now, cancellationToken, count);
            await chat.NoteAsync(booking, userId, $"Can't do this job. The customer gets the full {Conversation.Money(split.Refund, booking.Currency)} back.", null, now, cancellationToken);
            await audit.RecordAsync(userId, "problem.cant_do", "booking", bookingId, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            await chat.PublishAsync(cancellationToken);
            await alerts.BookingAsync(booking, BookingAlert.CancelledByProvider, cancellationToken);
            await marks.AnnounceAsync(cancellationToken);
            return await views.GetAsync(bookingId, cancellationToken);
        }

        if (photo is null)
        {
            return Result.Fail<BookingMoneyView>(ErrorKind.Validation, "problem.photo", "Add a photo, so the customer and CamCare can see it too.");
        }

        return await WithPhotoAsync(photo, userId, bookingId, now, async attachmentId =>
        {
            booking.OpenProviderReport(kind == ProblemKind.CustomerAbsent, now);
            await CloseExtraAsync(bookingId, now, cancellationToken);
            await unitOfWork.CheckpointAsync(cancellationToken);
            if (await money.OpenProblemAsync(bookingId, userId, kind, words, now + AnswerTime, now, cancellationToken) is not { } problemId)
            {
                return Result.Fail<BookingMoneyView>(ErrorKind.Conflict, "dispute.exists", "A problem was already reported for this booking.");
            }

            await money.AddEvidenceAsync(problemId, attachmentId!.Value, cancellationToken);
            await chat.NoteAsync(booking, userId, kind == ProblemKind.CantRepair ? "Reported a problem: it can't be repaired." : "Reported a problem: the customer isn't home or says no.", null, now, cancellationToken);
            await audit.RecordAsync(userId, kind == ProblemKind.CantRepair ? "problem.cant_repair" : "problem.customer_absent", "booking", bookingId, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            await chat.PublishAsync(cancellationToken);
            await alerts.BookingAsync(booking, BookingAlert.ProviderReported, cancellationToken);
            return await views.GetAsync(bookingId, cancellationToken);
        }, cancellationToken);
    }

    /// <summary>"Is this right?" Yes settles it at once. No goes to an admin, with the customer's side and a photo if they have one.</summary>
    public async Task<Result<BookingMoneyView>> AnswerAsync(Guid bookingId, bool agrees, string? text, byte[]? photo, CancellationToken cancellationToken)
    {
        var (failure, booking, userId) = await LoadAsync(bookingId, cancellationToken);
        if (failure is not null)
        {
            return Guard.Fail<BookingMoneyView>(failure);
        }

        if (booking!.CustomerId != userId)
        {
            return Result.Fail<BookingMoneyView>(ErrorKind.Forbidden, "booking.customer_only", "Only the customer can answer this.");
        }

        if (await money.FindDisputeForBookingAsync(bookingId, cancellationToken) is not { IsOpen: true, Kind: { } kind } problem || kind == ProblemKind.NobodyCame)
        {
            return Result.Fail<BookingMoneyView>(ErrorKind.Conflict, "problem.not_open", "There is no question to answer on this booking any more.");
        }

        if (problem.CustomerAgreed is not null)
        {
            return Result.Fail<BookingMoneyView>(ErrorKind.Conflict, "dispute.answered", "You already answered. CamCare decides now.");
        }

        var now = clock.UtcNow;
        if (agrees)
        {
            await unitOfWork.CheckpointAsync(cancellationToken);
            if (!await money.AnswerProblemAsync(problem.Id, agrees: true, null, now, cancellationToken)
                || !await settlement.SettleAsync(booking, problem, FaultOf(kind), userId, null, unitOfWork, now, cancellationToken))
            {
                return Result.Fail<BookingMoneyView>(ErrorKind.Conflict, "dispute.decided", "This problem was already decided.");
            }

            var split = JobSettlement.SplitFor(booking, FaultOf(kind));
            await chat.NoteAsync(booking, userId, $"Agreed. Refund: {Conversation.Money(split.Refund, booking.Currency)}.", null, now, cancellationToken);
            await audit.RecordAsync(userId, "problem.agreed", "booking", bookingId, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            await chat.PublishAsync(cancellationToken);
            await alerts.BookingAsync(booking, BookingAlert.ReportAgreed, cancellationToken, split.ProviderKeeps > 0 ? split.ProviderKeeps : null);
            return await views.GetAsync(bookingId, cancellationToken);
        }

        var words = (text ?? string.Empty).Trim();
        if (words.Length is < MinText or > MaxText)
        {
            return Result.Fail<BookingMoneyView>(ErrorKind.Validation, "problem.text", $"Say what happened in {MinText} to {MaxText} characters.");
        }

        return await WithPhotoAsync(photo, userId, bookingId, now, async attachmentId =>
        {
            await unitOfWork.CheckpointAsync(cancellationToken);
            if (!await money.AnswerProblemAsync(problem.Id, agrees: false, words, now, cancellationToken))
            {
                return Result.Fail<BookingMoneyView>(ErrorKind.Conflict, "dispute.answered", "You already answered. CamCare decides now.");
            }

            if (attachmentId is { } id)
            {
                await money.AddEvidenceAsync(problem.Id, id, cancellationToken);
            }

            await chat.NoteAsync(booking, userId, "Doesn't agree with the report. CamCare decides.", null, now, cancellationToken);
            await audit.RecordAsync(userId, "problem.not_agreed", "booking", bookingId, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            await chat.PublishAsync(cancellationToken);
            await alerts.BookingAsync(booking, BookingAlert.ReportNotAgreed, cancellationToken);
            return await views.GetAsync(bookingId, cancellationToken);
        }, cancellationToken);
    }

    /// <summary>Checks, cleans and stores the photo (if any), then runs the step that saves everything. Without a save, the file goes too.</summary>
    private async Task<Result<BookingMoneyView>> WithPhotoAsync(byte[]? photo, Guid userId, Guid bookingId, DateTimeOffset now, Func<Guid?, Task<Result<BookingMoneyView>>> save, CancellationToken cancellationToken)
    {
        if (photo is null)
        {
            return await save(null);
        }

        var clean = PhotoCleaner.Clean(photo);
        var attachment = Attachment.ProblemPhoto(userId, bookingId, clean.MimeType, clean.Bytes.Length, now);
        try
        {
            await storage.PutAsync(attachment.FileKey, clean.Bytes, clean.MimeType, cancellationToken);
        }
        catch (StorageFullException ex)
        {
            return Result.Fail<BookingMoneyView>(ErrorKind.Conflict, "storage.full", ex.Message);
        }

        var saved = false;
        try
        {
            await attachments.AddAsync(attachment, cancellationToken);
            var result = await save(attachment.Id);
            saved = result.IsSuccess;
            return result;
        }
        finally
        {
            if (!saved)
            {
                await storage.DeleteAsync(attachment.FileKey, CancellationToken.None);
            }
        }
    }

    private async Task CloseExtraAsync(Guid bookingId, DateTimeOffset now, CancellationToken cancellationToken) =>
        (await extras.FindOpenAsync(bookingId, cancellationToken))?.Withdraw(now);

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
