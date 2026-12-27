using CamCare.Domain.Common;

namespace CamCare.Domain.Providers;

public sealed record ApplicationDocument(string DocType, string FileKey);

public sealed class ProviderDocument : Entity
{
    internal ProviderDocument(Guid providerId, string docType, string fileKey, DateTimeOffset now)
    {
        ProviderId = providerId;
        DocType = docType;
        FileKey = fileKey;
        CreatedAt = now;
    }

    private ProviderDocument()
    {
    }

    public Guid ProviderId { get; private set; }
    public string DocType { get; private set; } = null!;
    public string FileKey { get; private set; } = null!;
    public DocStatus Status { get; private set; } = DocStatus.Pending;
    public Guid? ReviewedBy { get; private set; }
    public string? RejectReason { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    internal void Approve(Guid adminId)
    {
        Status = DocStatus.Approved;
        ReviewedBy = adminId;
        RejectReason = null;
    }

    internal void Reject(Guid adminId, string reason)
    {
        Status = DocStatus.Rejected;
        ReviewedBy = adminId;
        RejectReason = reason;
    }
}

/// <summary>One submission of the application, so the history of decisions is kept.</summary>
public sealed class ProviderVerification : Entity
{
    internal ProviderVerification(Guid providerId, DateTimeOffset now)
    {
        ProviderId = providerId;
        SubmittedAt = now;
    }

    private ProviderVerification()
    {
    }

    public Guid ProviderId { get; private set; }
    public DocStatus Status { get; private set; } = DocStatus.Pending;
    public Guid? DecidedBy { get; private set; }
    public string? DecisionNote { get; private set; }
    public DateTimeOffset SubmittedAt { get; private set; }
    public DateTimeOffset? DecidedAt { get; private set; }

    internal void Decide(DocStatus status, Guid adminId, string? note, DateTimeOffset now)
    {
        Status = status;
        DecidedBy = adminId;
        DecisionNote = note;
        DecidedAt = now;
    }
}

public sealed class ProviderCategoryLink
{
    public Guid ProviderId { get; init; }

    public Guid CategoryId { get; init; }

    public DocStatus Status { get; set; } = DocStatus.Pending;
}

/// <summary>
/// A provider and the process that gets them verified: draft, pending, then verified or rejected (BR-01).
/// The same moves are enforced again by a database trigger.
/// </summary>
public sealed class ProviderApplication : Entity
{
    private readonly List<ProviderDocument> _documents = [];
    private readonly List<ProviderVerification> _verifications = [];
    private readonly List<ProviderCategoryLink> _categories = [];

    private ProviderApplication()
    {
    }

    public string BusinessName { get; private set; } = null!;
    public ProviderType Type { get; private set; }
    public string? Bio { get; private set; }
    public ProviderStatus Status { get; private set; } = ProviderStatus.Draft;
    public DateTimeOffset? VerifiedAt { get; private set; }

    /// <summary>
    /// Customers book this provider's fixed-price services at once, by paying: the provider set the price and the hours
    /// already, so there is nothing to answer. Without it, every request waits for the provider to accept.
    /// </summary>
    public bool InstantBooking { get; private set; } = true;

    /// <summary>Set by the marks (3 in 30 days) until an admin has checked: new customers can't find or book this provider.</summary>
    public DateTimeOffset? PausedAt { get; private set; }

    /// <summary>Whether new customers can find and book them. Jobs they already have go on either way.</summary>
    public bool IsListed => Status == ProviderStatus.Verified && PausedAt is null;

    // A summary kept up to date by database triggers from reviews and response times. The application only reads it.
    public decimal RatingAvg { get; private set; }
    public int RatingCount { get; private set; }
    public int? AvgResponseMinutes { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public IReadOnlyList<ProviderDocument> Documents => _documents;
    public IReadOnlyList<ProviderVerification> Verifications => _verifications;
    public IReadOnlyList<ProviderCategoryLink> Categories => _categories;

    /// <summary>The provider profile has the same id as its user account.</summary>
    public static ProviderApplication Start(Guid userId, string businessName, ProviderType type, string? bio, DateTimeOffset now)
    {
        var application = new ProviderApplication { Id = userId, CreatedAt = now };
        application.SetDetails(businessName, type, bio, now);
        return application;
    }

    /// <summary>
    /// The name, type and description, as sent with the application. They can change until an admin approves it; after
    /// that only the description can (<see cref="UpdateBio"/>), because an admin checked the rest.
    /// </summary>
    public void SetDetails(string businessName, ProviderType type, string? bio, DateTimeOffset now)
    {
        if (Status is ProviderStatus.Verified or ProviderStatus.Suspended)
        {
            throw new DomainException("provider.already_decided", "An approved application cannot be changed.");
        }

        if (string.IsNullOrWhiteSpace(businessName) || businessName.Trim().Length > 150)
        {
            throw new DomainException("provider.business_name", "Give a business name of up to 150 characters.");
        }

        BusinessName = businessName.Trim();
        Type = type;
        UpdateBio(bio, now);
    }

    public void Submit(IEnumerable<ApplicationDocument> documents, IEnumerable<Guid> categoryIds, IReadOnlyCollection<string> requiredDocTypes, DateTimeOffset now)
    {
        if (Status is not (ProviderStatus.Draft or ProviderStatus.Rejected))
        {
            throw new DomainException("provider.cannot_submit", $"An application in status {Status} cannot be submitted.");
        }

        Replace(documents.ToList(), kept: [], categoryIds.Distinct().ToList(), requiredDocTypes, now);
        _verifications.Add(new ProviderVerification(Id, now));
        Move(ProviderStatus.Pending, now);
    }

    /// <summary>
    /// The applicant corrects an application that is still waiting. Documents not sent again stay; a new one replaces the
    /// old one of its type. It keeps its place in the queue. Answers the file keys that are no longer used.
    /// </summary>
    public IReadOnlyList<string> Change(IEnumerable<ApplicationDocument> documents, IEnumerable<Guid> categoryIds, IReadOnlyCollection<string> requiredDocTypes, DateTimeOffset now)
    {
        if (Status != ProviderStatus.Pending)
        {
            throw new DomainException("provider.already_decided", "Only an application that is still waiting can be changed.");
        }

        var docs = documents.ToList();
        var waiting = _documents.Where(d => d.Status == DocStatus.Pending).ToList();
        var dropped = waiting.Where(d => docs.Any(n => n.DocType == d.DocType) || !requiredDocTypes.Contains(d.DocType)).ToList();
        Replace(docs, waiting.Except(dropped).Select(d => d.DocType).ToList(), categoryIds.Distinct().ToList(), requiredDocTypes, now);
        foreach (var doc in dropped)
        {
            _documents.Remove(doc);
        }

        UpdatedAt = now;
        return dropped.Select(d => d.FileKey).Where(key => docs.All(n => n.FileKey != key)).ToList();
    }

    private void Replace(List<ApplicationDocument> docs, List<string> kept, List<Guid> categories, IReadOnlyCollection<string> requiredDocTypes, DateTimeOffset now)
    {
        if (categories.Count == 0)
        {
            throw new DomainException("provider.categories", "Choose at least one category.");
        }

        var missing = requiredDocTypes.Where(required => !kept.Contains(required) && docs.All(d => d.DocType != required)).ToList();
        if (missing.Count > 0)
        {
            throw new DomainException("provider.documents_missing", $"Missing documents: {string.Join(", ", missing)}.");
        }

        if (docs.Any(d => string.IsNullOrWhiteSpace(d.FileKey)))
        {
            throw new DomainException("provider.document_file", "Every document needs an uploaded file.");
        }

        foreach (var doc in docs)
        {
            _documents.Add(new ProviderDocument(Id, doc.DocType, doc.FileKey, now));
        }

        _categories.RemoveAll(link => !categories.Contains(link.CategoryId));
        foreach (var categoryId in categories.Where(c => _categories.All(link => link.CategoryId != c)))
        {
            _categories.Add(new ProviderCategoryLink { ProviderId = Id, CategoryId = categoryId });
        }
    }

    public void SetInstantBooking(bool enabled, DateTimeOffset now)
    {
        InstantBooking = enabled;
        UpdatedAt = now;
    }

    public void Approve(Guid adminId, string? note, DateTimeOffset now)
    {
        var verification = RequirePending();
        foreach (var doc in _documents.Where(d => d.Status == DocStatus.Pending))
        {
            doc.Approve(adminId);
        }

        foreach (var link in _categories.Where(c => c.Status == DocStatus.Pending))
        {
            link.Status = DocStatus.Approved;
        }

        verification.Decide(DocStatus.Approved, adminId, note, now);
        VerifiedAt = now;
        Move(ProviderStatus.Verified, now);
    }

    public void Reject(Guid adminId, string reason, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new DomainException("provider.reject_reason", "A reason is required to reject an application.");
        }

        var verification = RequirePending();
        foreach (var doc in _documents.Where(d => d.Status == DocStatus.Pending))
        {
            doc.Reject(adminId, reason.Trim());
        }

        verification.Decide(DocStatus.Rejected, adminId, reason.Trim(), now);
        Move(ProviderStatus.Rejected, now);
    }

    public const int MaxBioLength = 2000;

    /// <summary>
    /// The description customers read on the profile. It can change at any time without a new review; the business name
    /// and documents cannot, because an admin checked them.
    /// </summary>
    public void UpdateBio(string? bio, DateTimeOffset now)
    {
        var cleaned = string.IsNullOrWhiteSpace(bio) ? null : bio.Trim();
        if (cleaned is { Length: > MaxBioLength })
        {
            throw new DomainException("provider.bio", $"Keep the description under {MaxBioLength} characters.");
        }

        Bio = cleaned;
        UpdatedAt = now;
    }

    public void Suspend(DateTimeOffset now) => Move(ProviderStatus.Suspended, now);

    public void Reinstate(DateTimeOffset now) => Move(ProviderStatus.Verified, now);

    private ProviderVerification RequirePending()
    {
        if (Status != ProviderStatus.Pending)
        {
            throw new DomainException("provider.not_pending", "Only a pending application can be decided.");
        }

        return _verifications.LastOrDefault(v => v.Status == DocStatus.Pending)
            ?? throw new DomainException("provider.no_submission", "There is no submission to decide.");
    }

    private void Move(ProviderStatus next, DateTimeOffset now)
    {
        var allowed = (Status, next) switch
        {
            (ProviderStatus.Draft, ProviderStatus.Pending) => true,
            (ProviderStatus.Rejected, ProviderStatus.Pending) => true,
            (ProviderStatus.Pending, ProviderStatus.Verified) => true,
            (ProviderStatus.Pending, ProviderStatus.Rejected) => true,
            (ProviderStatus.Verified, ProviderStatus.Suspended) => true,
            (ProviderStatus.Suspended, ProviderStatus.Verified) => true,
            _ => false,
        };

        if (!allowed)
        {
            throw new DomainException("provider.illegal_transition", $"A provider cannot move from {Status} to {next}.");
        }

        Status = next;
        UpdatedAt = now;
    }
}
