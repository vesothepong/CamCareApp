using CamCare.Api.Infrastructure;
using CamCare.Application.Features.MoneySafety;
using CamCare.Application.Features.Trust;
using CamCare.Domain.Auth;
using Microsoft.AspNetCore.Mvc;

namespace CamCare.Api.Endpoints;

public sealed record ReportBody(string Reason);

public sealed record ResponseBody(string Response);

public sealed record PayoutAccountBody(PayoutAccountType Type, string? BankName, string? AccountName, string? AccountNumber, string? Khqr);

public sealed record RefundAccountBody(string? BankName, string? AccountName, string? AccountNumber, string? Khqr);

public sealed record ReferenceBody(string Reference);

public sealed record DisputeDecisionBody(DisputeDecision Decision, decimal? RefundAmount, string? Note, bool Mark = false);

public sealed record FaultBody(ProblemFault Fault, string? Note);

public sealed record OutsidePaymentBody(bool Paid, decimal? Amount, string? Note);

public sealed record PayoutBody(Guid ProviderId, decimal Amount, string Currency, string Reference);

/// <summary>
/// Money safety: what cancelling would refund, where a refund goes, reporting a problem, the provider's payout account, and the admin's queue
/// of refunds to send, problems to decide and payouts to make. Booking routes check inside that the caller takes part.
/// </summary>
public static class MoneyEndpoints
{
    public static RouteGroupBuilder MapMoneyEndpoints(this RouteGroupBuilder v1)
    {
        var bookings = v1.MapGroup("/bookings").WithTags("Bookings");

        bookings.MapGet("/{id:guid}/money", async (Guid id, BookingMoneyHandler handler, CancellationToken ct) =>
            (await handler.GetAsync(id, ct)).ToOk()).RequireAuthorization().WithName("GetBookingMoney");

        bookings.MapPost("/{id:guid}/refund-account", async (Guid id, RefundAccountBody body, BookingMoneyHandler handler, CancellationToken ct) =>
            (await handler.SaveRefundAccountAsync(id, body.BankName, body.AccountName, body.AccountNumber, body.Khqr, ct)).ToOk()).RequireAuthorization(Policies.Customer).WithName("SaveRefundAccount");

        bookings.MapPost("/{id:guid}/report", async (Guid id, ReportBody body, BookingMoneyHandler handler, CancellationToken ct) =>
            (await handler.ReportAsync(id, body.Reason ?? string.Empty, ct)).ToOk()).RequireAuthorization(Policies.Customer).WithName("ReportProblem");

        bookings.MapPost("/{id:guid}/report/response", async (Guid id, ResponseBody body, BookingMoneyHandler handler, CancellationToken ct) =>
            (await handler.RespondAsync(id, body.Response ?? string.Empty, ct)).ToOk()).RequireAuthorization(Policies.Provider).WithName("AnswerProblemReport");

        // The provider's report on a paid job, as multipart/form-data: "kind" (cant_do, cant_repair or customer_absent), "text",
        // and "photo" (JPEG or PNG, at most 5 MB; needed for the last two).
        bookings.MapPost("/{id:guid}/problem", (Guid id, [FromForm] string? kind, [FromForm] string? text, IFormFile? photo, ProblemHandler handler, CancellationToken ct) =>
            Kind(kind) is { } known
                ? PhotoForm.ReadAsync(photo, required: false, async bytes => (await handler.ReportAsync(id, known, text, bytes, ct)).ToOk(), ct)
                : Task.FromResult(Results.ValidationProblem(new Dictionary<string, string[]> { ["kind"] = ["Choose what the problem is."] })))
            .RequireAuthorization(Policies.Provider).DisableAntiforgery().WithName("ReportJobProblem");

        // The customer's answer to it, as multipart/form-data: "agrees" (true or false), and with false their "text" and an optional "photo".
        bookings.MapPost("/{id:guid}/problem/answer", (Guid id, [FromForm] bool agrees, [FromForm] string? text, IFormFile? photo, ProblemHandler handler, CancellationToken ct) =>
            PhotoForm.ReadAsync(photo, required: false, async bytes => (await handler.AnswerAsync(id, agrees, text, bytes, ct)).ToOk(), ct))
            .RequireAuthorization(Policies.Customer).DisableAntiforgery().WithName("AnswerJobProblem");

        // Half an hour after the job's time, when it was not started. The provider has 2 hours to answer.
        bookings.MapPost("/{id:guid}/nobody-came", async (Guid id, ProblemHandler handler, CancellationToken ct) =>
            (await handler.NobodyCameAsync(id, ct)).ToOk()).RequireAuthorization(Policies.Customer).WithName("ReportNobodyCame");

        // The provider's answer, as multipart/form-data: "came" (true or false), and with true their "text" and an optional "photo".
        bookings.MapPost("/{id:guid}/nobody-came/answer", (Guid id, [FromForm] bool came, [FromForm] string? text, IFormFile? photo, ProblemHandler handler, CancellationToken ct) =>
            PhotoForm.ReadAsync(photo, required: false, async bytes => (await handler.AnswerNobodyCameAsync(id, came, text, bytes, ct)).ToOk(), ct))
            .RequireAuthorization(Policies.Provider).DisableAntiforgery().WithName("AnswerNobodyCame");

        // The receipt for the parts, or a photo of the parts: multipart/form-data with the field "photo".
        bookings.MapPost("/{id:guid}/receipts", (Guid id, IFormFile? photo, PartsReceiptHandler handler, CancellationToken ct) =>
            PhotoForm.ReadAsync(photo, required: true, async bytes => (await handler.AddAsync(id, bytes!, ct)).ToOk(), ct))
            .RequireAuthorization(Policies.Provider).DisableAntiforgery().WithName("AddPartsReceipt");

        bookings.MapPost("/{id:guid}/outside-payment", async (Guid id, OutsidePaymentBody body, OutsidePaymentHandler handler, CancellationToken ct) =>
            (await handler.AnswerAsync(id, body.Paid, body.Amount, body.Note, ct)).ToOk()).RequireAuthorization(Policies.Customer).WithName("AnswerOutsidePayment");

        var provider = v1.MapGroup("/provider").WithTags("Provider").RequireAuthorization(Policies.Provider);

        provider.MapGet("/payouts", async (ProviderPayoutHandler handler, CancellationToken ct) =>
            (await handler.GetAsync(ct)).ToOk()).WithName("GetMyPayouts");

        provider.MapPut("/payout-account", async (PayoutAccountBody body, ProviderPayoutHandler handler, CancellationToken ct) =>
            (await handler.SaveAccountAsync(body.Type, body.BankName, body.AccountName, body.AccountNumber, body.Khqr, ct)).ToOk()).WithName("SavePayoutAccount");

        var admin = v1.MapGroup("/admin").WithTags("Admin").RequireAuthorization(Policies.AdminWithMfa);

        admin.MapGet("/money", async (AdminMoneyHandler handler, CancellationToken ct) =>
            (await handler.GetAsync(ct)).ToOk()).WithName("AdminMoneyQueue");

        admin.MapPost("/refunds/{id:guid}/sent", async (Guid id, ReferenceBody body, AdminMoneyHandler handler, CancellationToken ct) =>
            (await handler.MarkRefundSentAsync(id, body.Reference ?? string.Empty, ct)).ToOk()).WithName("AdminMarkRefundSent");

        admin.MapPost("/disputes/{id:guid}/decision", async (Guid id, DisputeDecisionBody body, AdminMoneyHandler handler, CancellationToken ct) =>
            (await handler.DecideDisputeAsync(id, body.Decision, body.RefundAmount, body.Mark, body.Note, ct)).ToOk()).WithName("AdminDecideDispute");

        admin.MapPost("/disputes/{id:guid}/fault", async (Guid id, FaultBody body, AdminMoneyHandler handler, CancellationToken ct) =>
            (await handler.DecideFaultAsync(id, body.Fault, body.Note, ct)).ToOk()).WithName("AdminDecideFault");

        admin.MapPost("/payouts", async (PayoutBody body, AdminMoneyHandler handler, CancellationToken ct) =>
            (await handler.PayAsync(body.ProviderId, body.Amount, body.Currency ?? "USD", body.Reference ?? string.Empty, ct)).ToOk()).WithName("AdminRecordPayout");

        return v1;
    }

    private static ProblemKind? Kind(string? value) => value switch
    {
        "cant_do" => ProblemKind.CantDo,
        "cant_repair" => ProblemKind.CantRepair,
        "customer_absent" => ProblemKind.CustomerAbsent,
        _ => null,
    };
}
