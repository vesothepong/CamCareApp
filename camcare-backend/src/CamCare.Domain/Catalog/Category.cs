using CamCare.Domain.Common;

namespace CamCare.Domain.Catalog;

/// <summary>A required document for providers who apply under a category (a row of category_document_rules).</summary>
public sealed class CategoryDocumentRule
{
    public Guid CategoryId { get; init; }

    public string DocType { get; init; } = null!;

    public bool IsRequired { get; set; } = true;
}

/// <summary>A group of services. Only admins create or change categories; a retired category stays for past bookings.</summary>
public sealed class Category : Entity
{
    private readonly List<CategoryDocumentRule> _documentRules = [];

    private Category()
    {
    }

    public Guid? ParentId { get; private set; }
    public string NameEn { get; private set; } = null!;
    public string? NameKm { get; private set; }
    public string? IconKey { get; private set; }
    public BookingType DefaultBookingType { get; private set; }
    public decimal? CommissionOverride { get; private set; }
    public bool IsActive { get; private set; } = true;
    public int SortOrder { get; private set; }

    public IReadOnlyList<CategoryDocumentRule> DocumentRules => _documentRules;

    public static Category Create(string nameEn, string? nameKm, string? iconKey, BookingType defaultBookingType, int sortOrder, IEnumerable<string> requiredDocTypes)
    {
        var category = new Category { DefaultBookingType = defaultBookingType, SortOrder = sortOrder };
        category.Rename(nameEn, nameKm, iconKey);
        category.SetRequiredDocuments(requiredDocTypes);
        return category;
    }

    public void Rename(string nameEn, string? nameKm, string? iconKey)
    {
        if (string.IsNullOrWhiteSpace(nameEn) || nameEn.Trim().Length > 100)
        {
            throw new DomainException("category.name", "Give an English name of up to 100 characters.");
        }

        if (nameKm is { Length: > 100 })
        {
            throw new DomainException("category.name_km", "Keep the Khmer name under 100 characters.");
        }

        NameEn = nameEn.Trim();
        NameKm = string.IsNullOrWhiteSpace(nameKm) ? null : nameKm.Trim();
        IconKey = string.IsNullOrWhiteSpace(iconKey) ? null : iconKey.Trim();
    }

    public void ChangeSettings(BookingType defaultBookingType, int sortOrder, decimal? commissionOverride)
    {
        if (commissionOverride is < 0 or > 100)
        {
            throw new DomainException("category.commission", "A commission must be between 0 and 100 percent.");
        }

        DefaultBookingType = defaultBookingType;
        SortOrder = sortOrder;
        CommissionOverride = commissionOverride;
    }

    public void SetRequiredDocuments(IEnumerable<string> docTypes)
    {
        var wanted = docTypes.Select(d => d.Trim()).Where(d => d.Length > 0).Distinct().ToList();
        if (wanted.Count == 0)
        {
            throw new DomainException("category.documents", "A category needs at least one required document, such as national_id.");
        }

        if (wanted.Any(d => d.Length > 30))
        {
            throw new DomainException("category.document_name", "Document type names have at most 30 characters.");
        }

        _documentRules.RemoveAll(r => !wanted.Contains(r.DocType));
        foreach (var doc in wanted.Where(d => _documentRules.All(r => r.DocType != d)))
        {
            _documentRules.Add(new CategoryDocumentRule { CategoryId = Id, DocType = doc });
        }
    }

    public void Retire() => IsActive = false;

    public void Restore() => IsActive = true;
}
