using CamCare.Application.Features.Categories;

namespace CamCare.Api.Endpoints;

public static class CategoryEndpoints
{
    public static RouteGroupBuilder MapCategoryEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("/categories", async (string? lang, ListCategoriesHandler handler, CancellationToken cancellationToken) =>
                Results.Ok(await handler.HandleAsync(new ListCategoriesQuery(lang ?? "en"), cancellationToken)))
            .AllowAnonymous()
            .WithName("ListCategories")
            .WithTags("Catalog");

        return group;
    }
}
