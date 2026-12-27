using CamCare.Api.Infrastructure;
using CamCare.Application.Common;
using CamCare.Application.Features.Chat;
using CamCare.Application.Features.Trust;
using CamCare.Domain.Auth;
using Microsoft.AspNetCore.Mvc;

namespace CamCare.Api.Endpoints;

public sealed record ProviderCheckBody(string? Note);

/// <summary>
/// Step 2, trust: provider photos, reports between the two sides of a booking, and the admin's report queue and review moderation.
/// </summary>
public static class TrustEndpoints
{
    public static RouteGroupBuilder MapTrustEndpoints(this RouteGroupBuilder v1)
    {
        // ---------- A provider's own photos ----------
        var photos = v1.MapGroup("/provider/photos").WithTags("Provider photos").RequireAuthorization(Policies.Provider);

        photos.MapGet("", async (ProviderPhotoHandler handler, CancellationToken ct) => (await handler.GetMineAsync(ct)).ToOk())
            .WithName("ListMyPhotos");

        // multipart/form-data: "photo" (JPEG or PNG, at most 5 MB), "kind" (profile or work) and an optional "caption" for a work photo.
        photos.MapPost("", async (IFormFile? photo, [FromForm] string? kind, [FromForm] string? caption, ProviderPhotoHandler handler, CancellationToken ct) =>
        {
            var parsed = kind?.Trim().ToLowerInvariant() switch
            {
                "profile" => PhotoKind.Profile,
                "work" => (PhotoKind?)PhotoKind.Work,
                _ => null,
            };
            if (parsed is null)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["kind"] = ["Say whether the photo is your profile photo (profile) or a photo of your work (work)."] });
            }

            if (photo is null || photo.Length == 0)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["photo"] = ["Attach a photo as the form field 'photo'."] });
            }

            if (photo.Length > PhotoCleaner.MaxBytes)
            {
                return Results.Problem(statusCode: StatusCodes.Status413PayloadTooLarge, title: "A photo can be at most 5 MB.",
                    extensions: new Dictionary<string, object?> { ["code"] = "photo.too_large" });
            }

            using var buffer = new MemoryStream((int)photo.Length);
            await photo.CopyToAsync(buffer, ct);
            return (await handler.AddAsync(parsed.Value, buffer.ToArray(), caption, ct)).ToOk();
        }).DisableAntiforgery().WithName("AddMyPhoto");

        photos.MapDelete("/{id:guid}", async (Guid id, ProviderPhotoHandler handler, CancellationToken ct) => (await handler.DeleteAsync(id, ct)).ToOk())
            .WithName("DeleteMyPhoto");

        // ---------- Reports (any signed-in person on their own bookings) ----------
        var reports = v1.MapGroup("/reports").WithTags("Reports");

        reports.MapPost("", async (ReportRequest body, ReportHandler handler, CancellationToken ct) => (await handler.FileAsync(body, ct)).ToOk())
            .WithName("FileReport");

        reports.MapGet("/mine", async (ReportHandler handler, CancellationToken ct) => (await handler.MineAsync(ct)).ToOk())
            .WithName("ListMyReports");

        // ---------- The provider's own record ----------
        v1.MapGet("/provider/record", async (ProviderCheckHandler handler, CancellationToken ct) => (await handler.MineAsync(ct)).ToOk())
            .RequireAuthorization(Policies.Provider).WithTags("Provider").WithName("GetMyRecord");

        // ---------- Admin: reports, reviews and photos ----------
        var admin = v1.MapGroup("/admin").WithTags("Admin trust").RequireAuthorization(Policies.AdminWithMfa);

        admin.MapGet("/reports", async (string? status, string? q, int? page, int? pageSize, AdminReportHandler handler, CancellationToken ct) =>
            TryStatus(status, out var parsed) ? (await handler.ListAsync(parsed, q, page, pageSize, ct)).ToOk() : BadFilter("status"))
            .WithName("AdminListReports");

        admin.MapPost("/reports/{id:guid}/decision", async (Guid id, ReportDecision body, AdminReportHandler handler, CancellationToken ct) =>
            (await handler.DecideAsync(id, body, ct)).ToOk()).WithName("AdminDecideReport");

        admin.MapGet("/reviews", async (string? filter, string? q, int? page, int? pageSize, AdminReviewHandler handler, CancellationToken ct) =>
        {
            ReviewFilter? parsed = filter?.Trim().ToLowerInvariant() switch
            {
                null or "" or "all" => ReviewFilter.All,
                "visible" => ReviewFilter.Visible,
                "hidden" => ReviewFilter.Hidden,
                "reported" => ReviewFilter.Reported,
                _ => null,
            };
            return parsed is null ? BadFilter("filter") : (await handler.ListAsync(parsed.Value, q, page, pageSize, ct)).ToOk();
        }).WithName("AdminListReviews");

        admin.MapPost("/reviews/{id:guid}/hide", async (Guid id, HideReviewRequest body, AdminReviewHandler handler, CancellationToken ct) =>
            (await handler.HideAsync(id, body, ct)).ToOk()).WithName("AdminHideReview");

        admin.MapPost("/reviews/{id:guid}/show", async (Guid id, AdminReviewHandler handler, CancellationToken ct) =>
            (await handler.ShowAsync(id, ct)).ToOk()).WithName("AdminShowReview");

        admin.MapGet("/provider-checks", async (ProviderCheckHandler handler, CancellationToken ct) => (await handler.ListAsync(ct)).ToOk())
            .WithName("AdminListProviderChecks");

        admin.MapPost("/provider-checks/{providerId:guid}", async (Guid providerId, ProviderCheckBody body, ProviderCheckHandler handler, CancellationToken ct) =>
            (await handler.CheckedAsync(providerId, body.Note, ct)).ToOk()).WithName("AdminProviderChecked");

        admin.MapGet("/providers/{providerId:guid}/photos", async (Guid providerId, ProviderPhotoHandler handler, CancellationToken ct) =>
            (await handler.GetForAdminAsync(providerId, ct)).ToOk()).WithName("AdminListProviderPhotos");

        admin.MapDelete("/providers/{providerId:guid}/photos/{photoId:guid}", async (Guid providerId, Guid photoId, ProviderPhotoHandler handler, CancellationToken ct) =>
            (await handler.RemoveAsAdminAsync(providerId, photoId, ct)).ToOk()).WithName("AdminRemoveProviderPhoto");

        return v1;
    }

    /// <summary>Empty means every report; otherwise "open" or "closed".</summary>
    private static bool TryStatus(string? value, out ReportStatus? status)
    {
        status = null;
        switch (value?.Trim().ToLowerInvariant())
        {
            case null or "":
                return true;
            case "open":
                status = ReportStatus.Open;
                return true;
            case "closed":
                status = ReportStatus.Closed;
                return true;
            default:
                return false;
        }
    }

    private static IResult BadFilter(string name) =>
        new Failure(ErrorKind.Validation, "admin.filter", $"Unknown {name}.").ToProblem();
}
