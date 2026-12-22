using CamCare.Api.Infrastructure;
using CamCare.Application.Features.Accounts;
using CamCare.Application.Features.Admin;
using CamCare.Application.Features.Legal;
using CamCare.Domain.Auth;

namespace CamCare.Api.Endpoints;

/// <summary>
/// Step 3: deleting your account, the Help contacts, the privacy policy and terms, and the admin's settings and CSV exports.
/// </summary>
public static class AccountEndpoints
{
    public static RouteGroupBuilder MapAccountEndpoints(this RouteGroupBuilder v1)
    {
        // ---------- Deleting your account ----------
        var me = v1.MapGroup("/me").WithTags("Account").RequireAuthorization();

        me.MapGet("/deletion", async (AccountDeletionHandler handler, CancellationToken ct) => (await handler.CheckAsync(ct)).ToOk())
            .WithName("CheckAccountDeletion");

        // A POST with the password in the body (a DELETE body is dropped by some clients). Limited like sign-in, so the
        // password cannot be guessed here.
        me.MapPost("/delete", async (DeleteAccountRequest body, AccountDeletionHandler handler, CancellationToken ct) =>
        {
            var result = await handler.DeleteAsync(body, ct);
            return result.IsSuccess ? Results.NoContent() : result.Failure!.ToProblem();
        }).RequireRateLimiting("auth").WithName("DeleteMyAccount");

        // ---------- Public pages ----------
        var open = v1.MapGroup("").WithTags("Help").AllowAnonymous();

        open.MapGet("/support", (SupportSettings support) => Results.Ok(SupportInfo.View(support))).WithName("GetSupport");

        open.MapGet("/legal/{kind}", (string kind, string? lang) =>
            LegalDocuments.Find(kind, lang) is { } doc ? Results.Ok(doc) : Results.NotFound()).WithName("GetLegalDocument");

        // ---------- Admin: settings and exports ----------
        var admin = v1.MapGroup("/admin").WithTags("Admin settings").RequireAuthorization(Policies.AdminWithMfa);

        admin.MapGet("/settings", async (PlatformSettingsHandler handler, CancellationToken ct) => (await handler.GetAsync(ct)).ToOk())
            .WithName("AdminGetSettings");

        admin.MapPut("/settings/commission", async (CommissionRequest body, PlatformSettingsHandler handler, CancellationToken ct) =>
            (await handler.SetCommissionAsync(body, ct)).ToOk()).WithName("AdminSetCommission");

        admin.MapGet("/exports/payouts-due.csv", async (ExportHandler handler, CancellationToken ct) => File(await handler.PayoutsDueAsync(ct)))
            .WithName("AdminExportPayoutsDue");

        admin.MapGet("/exports/payouts.csv", async (DateOnly? from, DateOnly? to, ExportHandler handler, CancellationToken ct) =>
            File(await handler.PayoutsAsync(from, to, ct))).WithName("AdminExportPayouts");

        admin.MapGet("/exports/bookings.csv", async (DateOnly? from, DateOnly? to, ExportHandler handler, CancellationToken ct) =>
            File(await handler.BookingsAsync(from, to, ct))).WithName("AdminExportBookings");

        return v1;
    }

    private static IResult File(Application.Common.Result<CsvFile> result) =>
        result.IsSuccess ? Results.File(result.Value!.Content, "text/csv; charset=utf-8", result.Value.FileName) : result.Failure!.ToProblem();
}
