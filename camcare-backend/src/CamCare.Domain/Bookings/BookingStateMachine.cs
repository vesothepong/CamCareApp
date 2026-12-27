namespace CamCare.Domain.Bookings;

/// <summary>
/// The legal booking status moves. This table must stay identical to the booking_status_transitions
/// seed in the database; the SelfCheck project compares the two.
/// </summary>
public static class BookingStateMachine
{
    private static readonly Dictionary<BookingStatus, BookingStatus[]> Moves = new()
    {
        [BookingStatus.Requested] = [BookingStatus.Accepted, BookingStatus.Declined, BookingStatus.Expired, BookingStatus.Cancelled],
        [BookingStatus.Accepted] = [BookingStatus.InspectionScheduled, BookingStatus.Quoted, BookingStatus.PaymentPending, BookingStatus.Cancelled, BookingStatus.Expired],
        [BookingStatus.InspectionScheduled] = [BookingStatus.Quoted, BookingStatus.Cancelled],
        [BookingStatus.Quoted] = [BookingStatus.PaymentPending, BookingStatus.Declined, BookingStatus.Rejected, BookingStatus.Expired, BookingStatus.Cancelled],
        [BookingStatus.PaymentPending] = [BookingStatus.Paid, BookingStatus.Expired, BookingStatus.Cancelled],
        [BookingStatus.Paid] = [BookingStatus.InProgress, BookingStatus.Cancelled, BookingStatus.Disputed],
        [BookingStatus.InProgress] = [BookingStatus.AwaitingConfirmation, BookingStatus.Cancelled, BookingStatus.Disputed],
        [BookingStatus.AwaitingConfirmation] = [BookingStatus.Completed, BookingStatus.Disputed],
        [BookingStatus.Completed] = [BookingStatus.Disputed],
        [BookingStatus.Disputed] = [BookingStatus.Refunded, BookingStatus.Completed, BookingStatus.Cancelled],
        [BookingStatus.Cancelled] = [BookingStatus.Refunded],
    };

    public static bool CanMove(BookingStatus from, BookingStatus to) =>
        Moves.TryGetValue(from, out var targets) && targets.Contains(to);

    public static IReadOnlyCollection<(BookingStatus From, BookingStatus To)> AllMoves() =>
        Moves.SelectMany(pair => pair.Value.Select(to => (pair.Key, to))).ToList();

    /// <summary>Paid and not finished: the time belongs to this booking for good.</summary>
    public static bool IsPaidJob(BookingStatus status) =>
        status is BookingStatus.Paid or BookingStatus.InProgress or BookingStatus.AwaitingConfirmation;

    /// <summary>Statuses in which the provider's time slot is taken (BR-09).</summary>
    public static bool HoldsSlot(BookingStatus status) =>
        status is BookingStatus.PaymentPending or BookingStatus.Paid or BookingStatus.InProgress or BookingStatus.AwaitingConfirmation;
}
