using CamCare.Application.Abstractions;
using CamCare.Domain;

namespace CamCare.Application.Features.Categories;

public sealed record ListCategoriesQuery(string Language);

public sealed record CategoryView(Guid Id, string Name, BookingType DefaultBookingType);

public sealed class ListCategoriesHandler(ICatalogReadStore store)
{
    public async Task<IReadOnlyList<CategoryView>> HandleAsync(ListCategoriesQuery query, CancellationToken cancellationToken)
    {
        var categories = await store.ListActiveCategoriesAsync(cancellationToken);
        var khmer = string.Equals(query.Language, "km", StringComparison.OrdinalIgnoreCase);

        // Khmer names are empty until translated, so the app falls back to English.
        return categories
            .OrderBy(c => c.SortOrder)
            .Select(c => new CategoryView(c.Id, khmer && !string.IsNullOrWhiteSpace(c.NameKm) ? c.NameKm : c.NameEn, c.DefaultBookingType))
            .ToList();
    }
}
