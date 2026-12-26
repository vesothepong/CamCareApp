using CamCare.Api.Infrastructure;
using CamCare.Application.Abstractions;
using CamCare.Application.Features.Marketplace;
using CamCare.Application.Features.Reviews;
using CamCare.Domain.Bookings;
using CamCare.Domain;
using CamCare.Domain.Auth;

namespace CamCare.Api.Endpoints;

public sealed record CategoryBody(string NameEn, string? NameKm, string? IconKey, BookingType DefaultBookingType, int SortOrder, decimal? CommissionOverride, List<string> RequiredDocuments);

public sealed record ServiceBody(Guid CategoryId, string TitleEn, string? TitleKm, string? Description, BookingType BookingType, decimal? BasePrice, string Currency, int? DurationMinutes);

public sealed record HoursBody(List<HoursBlock> Blocks);

public sealed record DistrictsBody(List<string> Districts);

public sealed record InstantBookingBody(bool Enabled);

public sealed record WorkAreaBody(decimal Latitude, decimal Longitude, int RadiusKm);

public sealed record TimeOffBody(DateTimeOffset StartsAt, DateTimeOffset EndsAt, string? Reason);

/// <summary>Search and provider pages (public), category admin (admin with a second factor), and the provider's own services and schedule.</summary>
public static class MarketplaceEndpoints
{
    public static RouteGroupBuilder MapMarketplaceEndpoints(this RouteGroupBuilder v1)
    {
        // ---------- Public: customers browse before they sign in ----------
        var browse = v1.MapGroup("").WithTags("Catalog").AllowAnonymous();

        browse.MapGet("/providers", async (Guid? categoryId, string? district, decimal? minRating, decimal? maxPrice, string? sort, decimal? latitude, decimal? longitude, bool? anywhere, int? page, int? pageSize, DiscoveryHandler handler, CancellationToken ct) =>
        {
            var order = Enum.TryParse<ProviderSort>(sort, ignoreCase: true, out var parsed) ? parsed : ProviderSort.Rating;
            var query = new ProviderSearchQuery(categoryId, district, minRating, maxPrice, order, page ?? 1, pageSize ?? 20)
            {
                Near = MapPin.From(latitude, longitude),
                Anywhere = anywhere ?? false,
            };
            return (await handler.SearchAsync(query, ct)).ToOk();
        }).WithName("SearchProviders");

        browse.MapGet("/providers/{providerId:guid}", async (Guid providerId, string? lang, DiscoveryHandler handler, CancellationToken ct) =>
            (await handler.GetProfileAsync(providerId, lang ?? "en", ct)).ToOk()).WithName("GetProviderProfile");

        browse.MapGet("/providers/{providerId:guid}/reach", async (Guid providerId, decimal latitude, decimal longitude, string? district, DiscoveryHandler handler, CancellationToken ct) =>
            (await handler.GetReachAsync(providerId, new MapPin(latitude, longitude), district, ct)).ToOk()).WithName("GetProviderReach");

        browse.MapGet("/providers/{providerId:guid}/reviews", async (Guid providerId, int? page, int? pageSize, string? lang, ReviewHandler handler, CancellationToken ct) =>
            (await handler.ListAsync(providerId, lang ?? "en", page ?? 1, pageSize ?? 20, ct)).ToOk()).WithName("ListProviderReviews");

        browse.MapGet("/services/{serviceId:guid}/availability", async (Guid serviceId, DateOnly date, string? include, DiscoveryHandler handler, CancellationToken ct) =>
            string.Equals(include, "taken", StringComparison.OrdinalIgnoreCase)
                ? (await handler.GetDaySlotsAsync(serviceId, date, ct)).ToOk()
                : (await handler.GetAvailabilityAsync(serviceId, date, ct)).ToOk()).WithName("GetAvailability");

        browse.MapGet("/services/{serviceId:guid}/availability/days", async (Guid serviceId, DateOnly from, int? days, DiscoveryHandler handler, CancellationToken ct) =>
            (await handler.GetDaysAsync(serviceId, from, days ?? 14, ct)).ToOk()).WithName("GetAvailabilityDays");

        // ---------- Admin: categories ----------
        var admin = v1.MapGroup("/admin/categories").WithTags("Admin").RequireAuthorization(Policies.AdminWithMfa);

        admin.MapGet("", async (CategoryAdminHandler handler, CancellationToken ct) => (await handler.ListAsync(ct)).ToOk()).WithName("AdminListCategories");

        admin.MapPost("", async (CategoryBody body, CategoryAdminHandler handler, CancellationToken ct) =>
        {
            var result = await handler.CreateAsync(ToCommand(body), ct);
            return result.IsSuccess ? Results.Created($"/api/v1/admin/categories/{result.Value!.Id}", result.Value) : result.Failure!.ToProblem();
        }).WithName("CreateCategory");

        admin.MapPut("/{id:guid}", async (Guid id, CategoryBody body, CategoryAdminHandler handler, CancellationToken ct) =>
            (await handler.UpdateAsync(id, ToCommand(body), ct)).ToOk()).WithName("UpdateCategory");

        admin.MapPost("/{id:guid}/retire", async (Guid id, CategoryAdminHandler handler, CancellationToken ct) =>
            (await handler.SetActiveAsync(id, active: false, ct)).ToOk()).WithName("RetireCategory");

        admin.MapPost("/{id:guid}/restore", async (Guid id, CategoryAdminHandler handler, CancellationToken ct) =>
            (await handler.SetActiveAsync(id, active: true, ct)).ToOk()).WithName("RestoreCategory");

        // ---------- Provider: own services ----------
        var services = v1.MapGroup("/provider/services").WithTags("Provider").RequireAuthorization(Policies.Provider);

        services.MapGet("", async (ProviderServicesHandler handler, CancellationToken ct) => (await handler.ListMineAsync(ct)).ToOk()).WithName("ListMyServices");

        services.MapPost("", async (ServiceBody body, ProviderServicesHandler handler, CancellationToken ct) =>
        {
            var result = await handler.CreateAsync(ToCommand(body), ct);
            return result.IsSuccess ? Results.Created($"/api/v1/provider/services/{result.Value!.Id}", result.Value) : result.Failure!.ToProblem();
        }).WithName("CreateService");

        services.MapPut("/{id:guid}", async (Guid id, ServiceBody body, ProviderServicesHandler handler, CancellationToken ct) =>
            (await handler.UpdateAsync(id, ToCommand(body), ct)).ToOk()).WithName("UpdateService");

        services.MapPost("/{id:guid}/activate", async (Guid id, ProviderServicesHandler handler, CancellationToken ct) =>
            (await handler.SetActiveAsync(id, active: true, ct)).ToOk()).WithName("ActivateService");

        services.MapPost("/{id:guid}/deactivate", async (Guid id, ProviderServicesHandler handler, CancellationToken ct) =>
            (await handler.SetActiveAsync(id, active: false, ct)).ToOk()).WithName("DeactivateService");

        // ---------- Provider: earnings ----------
        v1.MapGet("/provider/earnings", async (string? month, string? lang, EarningsHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(month, lang, ct)).ToOk())
            .WithTags("Provider")
            .RequireAuthorization(Policies.Provider)
            .WithName("GetMyEarnings");

        v1.MapGet("/provider/earnings/statement.csv", async (string? month, string? lang, EarningsHandler handler, CancellationToken ct) =>
            {
                var file = await handler.StatementAsync(month, lang, ct);
                return file.IsSuccess ? Results.File(file.Value!.Content, "text/csv; charset=utf-8", file.Value.FileName) : file.Failure!.ToProblem();
            })
            .WithTags("Provider")
            .RequireAuthorization(Policies.Provider)
            .WithName("DownloadMyStatement");

        // ---------- Provider: schedule ----------
        var schedule = v1.MapGroup("/provider/schedule").WithTags("Provider").RequireAuthorization(Policies.Provider);

        schedule.MapGet("", async (ScheduleHandler handler, CancellationToken ct) => (await handler.GetMineAsync(ct)).ToOk()).WithName("GetMySchedule");

        schedule.MapPut("/hours", async (HoursBody body, ScheduleHandler handler, CancellationToken ct) =>
            body.Blocks is null ? Results.ValidationProblem(new Dictionary<string, string[]> { ["Blocks"] = ["Send the whole week as a list of blocks."] })
                : (await handler.SetHoursAsync(body.Blocks, ct)).ToOk()).WithName("SetWorkingHours");

        schedule.MapPut("/districts", async (DistrictsBody body, ScheduleHandler handler, CancellationToken ct) =>
            (await handler.SetDistrictsAsync(body.Districts ?? [], ct)).ToOk()).WithName("SetServiceDistricts");

        // On: customers book fixed-price services by paying. Off: every request waits for the provider to accept.
        schedule.MapPut("/instant-booking", async (InstantBookingBody body, ScheduleHandler handler, CancellationToken ct) =>
            (await handler.SetInstantBookingAsync(body.Enabled, ct)).ToOk()).WithName("SetInstantBooking");

        schedule.MapPut("/work-area", async (WorkAreaBody body, ScheduleHandler handler, CancellationToken ct) =>
            (await handler.SetWorkAreaAsync(body.Latitude, body.Longitude, body.RadiusKm, ct)).ToOk()).WithName("SetWorkArea");

        schedule.MapPost("/time-off", async (TimeOffBody body, ScheduleHandler handler, CancellationToken ct) =>
            (await handler.AddTimeOffAsync(body.StartsAt, body.EndsAt, body.Reason, ct)).ToOk()).WithName("AddTimeOff");

        schedule.MapDelete("/time-off/{id:guid}", async (Guid id, ScheduleHandler handler, CancellationToken ct) =>
        {
            var result = await handler.RemoveTimeOffAsync(id, ct);
            return result.IsSuccess ? Results.NoContent() : result.Failure!.ToProblem();
        }).WithName("RemoveTimeOff");

        return v1;
    }

    private static CategoryCommand ToCommand(CategoryBody b) =>
        new(b.NameEn ?? string.Empty, b.NameKm, b.IconKey, b.DefaultBookingType, b.SortOrder, b.CommissionOverride, b.RequiredDocuments ?? []);

    private static ServiceCommand ToCommand(ServiceBody b) =>
        new(b.CategoryId, b.TitleEn ?? string.Empty, b.TitleKm, b.Description, b.BookingType, b.BasePrice, b.Currency ?? "USD", b.DurationMinutes);
}
