using CamCare.Api.Infrastructure;
using CamCare.Application.Features.MoneySafety;
using CamCare.Domain.Auth;

namespace CamCare.Api.Endpoints;

public sealed record ReportBody(string Reason);

public sealed record ResponseBody(string Response);

public sealed record PayoutAccountBody(PayoutAccountType Type, string? BankName, string? AccountName, string? AccountNumber, string? Khqr);

public sealed record RefundAccountBody(string? BankName, string? AccountName, string? AccountNumber, string? Khqr);

public sealed record ReferenceBody(string Reference);

public sealed record DisputeDecisionBody(DisputeDecision Decision, decimal? RefundAmount, string? Note);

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
            (await handler.DecideDisputeAsync(id, body.Decision, body.RefundAmount, body.Note, ct)).ToOk()).WithName("AdminDecideDispute");

        admin.MapPost("/payouts", async (PayoutBody body, AdminMoneyHandler handler, CancellationToken ct) =>
            (await handler.PayAsync(body.ProviderId, body.Amount, body.Currency ?? "USD", body.Reference ?? string.Empty, ct)).ToOk()).WithName("AdminRecordPayout");

        return v1;
    }
}
