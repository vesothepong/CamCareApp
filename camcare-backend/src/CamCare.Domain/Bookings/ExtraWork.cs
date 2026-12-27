using CamCare.Domain.Common;

namespace CamCare.Domain.Bookings;

public enum ExtraWorkStatus
{
    /// <summary>Waits for the customer: pay it, or keep only the first job.</summary>
    Asked,
    Paid,

    /// <summary>The customer wants only the first job.</summary>
    Declined,

    /// <summary>The provider took it back, or the job ended first.</summary>
    Withdrawn,
}

/// <summary>
/// A different problem the provider finds during a job, with its own price. The price of the first job never goes up: the
/// customer pays the extra in the app before the provider starts on it, or keeps only the first job.
/// </summary>
public sealed class ExtraWork : Entity
{
    public const int MinDescription = 5;
    public const int MaxDescription = 300;

    /// <summary>More than this on one visit is a new job, with its own request.</summary>
    public const int MaxPerBooking = 3;

    private ExtraWork()
    {
    }

    public Guid BookingId { get; private set; }
    public string Description { get; private set; } = null!;
    public decimal LaborAmount { get; private set; }

    /// <summary>Parts and materials: the customer pays them, and CamCare takes no commission on them.</summary>
    public decimal PartsAmount { get; private set; }
    public string Currency { get; private set; } = "USD";
    public ExtraWorkStatus Status { get; private set; }

    /// <summary>CamCare's commission on it, fixed when it is paid.</summary>
    public decimal? CommissionAmount { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? ClosedAt { get; private set; }

    public decimal Amount => LaborAmount + PartsAmount;

    public static ExtraWork Ask(Booking booking, string? description, decimal labor, decimal parts, DateTimeOffset now)
    {
        if (booking.Status != BookingStatus.InProgress)
        {
            throw new DomainException("extra.not_started", "Ask for extra work while you are doing the job. Start the job first.");
        }

        var text = (description ?? string.Empty).Trim();
        if (text.Length is < MinDescription or > MaxDescription)
        {
            throw new DomainException("extra.description", $"Say what else is broken, in {MinDescription} to {MaxDescription} characters.");
        }

        if (labor < 0 || parts < 0 || labor + parts <= 0 || decimal.Round(labor, 2) != labor || decimal.Round(parts, 2) != parts)
        {
            throw new DomainException("extra.amount", "Give a price above zero, with at most two decimals.");
        }

        return new ExtraWork
        {
            BookingId = booking.Id,
            Description = text,
            LaborAmount = labor,
            PartsAmount = parts,
            Currency = booking.Currency,
            Status = ExtraWorkStatus.Asked,
            CreatedAt = now,
        };
    }

    public void MarkPaid(decimal commission, DateTimeOffset now)
    {
        Close(ExtraWorkStatus.Paid, now);
        CommissionAmount = commission;
    }

    public void Decline(DateTimeOffset now) => Close(ExtraWorkStatus.Declined, now);

    public void Withdraw(DateTimeOffset now) => Close(ExtraWorkStatus.Withdrawn, now);

    private void Close(ExtraWorkStatus status, DateTimeOffset now)
    {
        if (Status != ExtraWorkStatus.Asked)
        {
            throw new DomainException("extra.closed", "This extra work was already answered.");
        }

        Status = status;
        ClosedAt = now;
    }
}
