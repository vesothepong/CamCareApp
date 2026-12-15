using CamCare.Domain.Common;

namespace CamCare.Domain.Quotations;

/// <summary>One version of a quotation. Its lines, total and proposed time never change after it is sent (BR-04).</summary>
public sealed class QuotationVersion : Entity
{
    private readonly List<QuotationLine> _lines = [];

    private QuotationVersion()
    {
    }

    internal QuotationVersion(int versionNo, List<QuotationLine> lines, DateTimeOffset validUntil, string? note, Guid? supersedesId, TimeRange? proposedSlot, DateTimeOffset now)
    {
        var currencies = lines.Select(l => l.Currency).Distinct().ToList();
        if (currencies.Count != 1)
        {
            throw new DomainException("quotation.currency_mix", "All lines of a quotation must use one currency.");
        }

        _lines = lines;
        VersionNo = versionNo;
        ValidUntil = validUntil.ToUniversalTime(); // the database driver accepts only UTC times
        Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        SupersedesId = supersedesId;
        ProposedStart = proposedSlot?.Start;
        ProposedEnd = proposedSlot?.End;
        Status = QuotationStatus.Pending;
        Currency = currencies[0];
        TotalAmount = lines.Select(line => line.Amount).Aggregate((sum, next) => sum + next).Amount;
        CreatedAt = now;
    }

    public int VersionNo { get; private set; }
    public QuotationStatus Status { get; private set; }
    public decimal TotalAmount { get; private set; }
    public string Currency { get; private set; } = "USD";
    public DateTimeOffset ValidUntil { get; private set; }
    public string? Note { get; private set; }
    public Guid? SupersedesId { get; private set; }
    public DateTimeOffset? ProposedStart { get; private set; }
    public DateTimeOffset? ProposedEnd { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    public Money Total => new(TotalAmount, Currency);

    public TimeRange? ProposedSlot => ProposedStart is { } start && ProposedEnd is { } end ? new TimeRange(start, end) : null;

    public IReadOnlyList<QuotationLine> Lines => _lines;

    internal void SetStatus(QuotationStatus status) => Status = status;
}

/// <summary>The quotation of one booking: a list of versions where only the latest can be pending (BR-05).</summary>
public sealed class Quotation : Entity
{
    public const int MaxLines = 30;
    public static readonly TimeSpan MaxValidity = TimeSpan.FromDays(14);

    private readonly List<QuotationVersion> _versions = [];

    private Quotation()
    {
    }

    public Quotation(Guid bookingId, DateTimeOffset now)
    {
        BookingId = bookingId;
        CreatedAt = now;
    }

    public Guid BookingId { get; private set; }
    public QuotationStatus Status { get; private set; } = QuotationStatus.Pending;
    public DateTimeOffset CreatedAt { get; private set; }

    public IReadOnlyList<QuotationVersion> Versions => _versions;

    public QuotationVersion? Latest => _versions.Count == 0 ? null : _versions.MaxBy(v => v.VersionNo);

    /// <summary>Adds a new version and supersedes the one that was pending or sent back for revision.</summary>
    public QuotationVersion AddVersion(IEnumerable<QuotationLine> lines, DateTimeOffset validUntil, string? note, DateTimeOffset now, TimeRange? proposedSlot = null)
    {
        var lineList = lines.ToList();
        if (lineList.Count == 0)
        {
            throw new DomainException("quotation.empty", "A quotation needs at least one line.");
        }

        if (lineList.Count > MaxLines)
        {
            throw new DomainException("quotation.too_many_lines", $"A quotation can have at most {MaxLines} lines.");
        }

        if (validUntil <= now)
        {
            throw new DomainException("quotation.validity", "A quotation must be valid for some time after it is sent.");
        }

        if (validUntil - now > MaxValidity)
        {
            throw new DomainException("quotation.validity_too_long", "A quotation can be valid for at most 14 days.");
        }

        if (note is { Length: > 1000 })
        {
            throw new DomainException("quotation.note", "Keep the note under 1000 characters.");
        }

        if (proposedSlot is { } slot && slot.Start <= now)
        {
            throw new DomainException("quotation.slot_past", "The proposed job time must be in the future.");
        }

        if (Status is QuotationStatus.Accepted or QuotationStatus.Rejected)
        {
            throw new DomainException("quotation.closed", "This quotation is closed and cannot get a new version.");
        }

        var previous = Latest;
        if (previous is { Status: QuotationStatus.Pending or QuotationStatus.RevisionRequested or QuotationStatus.Expired })
        {
            previous.SetStatus(QuotationStatus.Superseded);
        }

        var version = new QuotationVersion((previous?.VersionNo ?? 0) + 1, lineList, validUntil, note, previous?.Id, proposedSlot, now);
        _versions.Add(version);
        Status = QuotationStatus.Pending;
        return version;
    }

    public QuotationVersion Accept(Guid versionId, DateTimeOffset now)
    {
        var version = RequirePending(versionId);
        if (now > version.ValidUntil)
        {
            version.SetStatus(QuotationStatus.Expired);
            Status = QuotationStatus.Expired;
            throw new DomainException("quotation.expired", "This quotation has expired. Ask the provider for a new one.");
        }

        version.SetStatus(QuotationStatus.Accepted);
        Status = QuotationStatus.Accepted;
        return version;
    }

    public void RequestRevision(Guid versionId)
    {
        RequirePending(versionId).SetStatus(QuotationStatus.RevisionRequested);
        Status = QuotationStatus.RevisionRequested;
    }

    public void Reject(Guid versionId)
    {
        RequirePending(versionId).SetStatus(QuotationStatus.Rejected);
        Status = QuotationStatus.Rejected;
    }

    private QuotationVersion RequirePending(Guid versionId)
    {
        var version = _versions.FirstOrDefault(v => v.Id == versionId)
            ?? throw new DomainException("quotation.version_missing", "That quotation version does not exist.");

        if (version.Status != QuotationStatus.Pending || version != Latest)
        {
            throw new DomainException("quotation.not_pending", "Only the latest pending version can be decided.");
        }

        return version;
    }
}
