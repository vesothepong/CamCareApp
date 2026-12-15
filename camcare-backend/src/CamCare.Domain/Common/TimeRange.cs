namespace CamCare.Domain.Common;

/// <summary>A start and an end. Two ranges that only touch at an edge do not overlap.</summary>
public readonly record struct TimeRange
{
    public DateTimeOffset Start { get; }
    public DateTimeOffset End { get; }

    public TimeRange(DateTimeOffset start, DateTimeOffset end)
    {
        if (end <= start)
        {
            throw new DomainException("time.range", "The end must be after the start.");
        }

        // PostgreSQL timestamptz accepts only UTC offsets from the data driver, so ranges are kept in UTC.
        Start = start.ToUniversalTime();
        End = end.ToUniversalTime();
    }

    public bool Overlaps(TimeRange other) => Start < other.End && other.Start < End;
}
