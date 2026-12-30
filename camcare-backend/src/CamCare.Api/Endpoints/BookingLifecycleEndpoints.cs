using CamCare.Api.Infrastructure;
using CamCare.Application.Features.Bookings;
using CamCare.Application.Features.Chat;
using CamCare.Application.Features.Reviews;
using CamCare.Domain;
using CamCare.Domain.Auth;

namespace CamCare.Api.Endpoints;

public sealed record ReasonBody(string Reason);

/// <param name="Labor">The provider's work.</param>
/// <param name="Parts">What they have to buy; CamCare takes no commission on it.</param>
public sealed record ExtraWorkBody(string? Description, decimal Labor, decimal Parts);

public sealed record QuotationBody(List<QuotationLineInput> Lines, DateTimeOffset ValidUntil, string? Note, DateTimeOffset ProposedStart, DateTimeOffset ProposedEnd);

public sealed record DecisionOnQuotationBody(QuotationDecision Decision);

public sealed record BookingPage(IReadOnlyList<CamCare.Application.Features.Marketplace.BookingView> Items, int Total, int Page, int PageSize);

/// <summary>
/// Everything after a booking is requested. Every route checks inside the handler that the caller takes part in the booking;
/// someone who does not gets 404, so booking ids reveal nothing.
/// </summary>
public static class BookingLifecycleEndpoints
{
    public static RouteGroupBuilder MapBookingLifecycleEndpoints(this RouteGroupBuilder v1)
    {
        var bookings = v1.MapGroup("/bookings").WithTags("Bookings");

        // ?as=provider lists the bookings a provider received; the default lists the caller's own requests.
        // ?active=true gives only what is still going on, ?active=false only what is over.
        bookings.MapGet("", async (string? @as, string? status, bool? active, int? page, int? pageSize, string? lang, BookingLifecycleHandler handler, BookingLabeler labeler, CancellationToken ct) =>
        {
            BookingStatus? filter = null;
            if (!string.IsNullOrWhiteSpace(status))
            {
                if (!Enum.TryParse<BookingStatus>(status.Replace("_", string.Empty, StringComparison.Ordinal), ignoreCase: true, out var parsed))
                {
                    return Results.ValidationProblem(new Dictionary<string, string[]> { ["status"] = ["Unknown status."] });
                }

                filter = parsed;
            }

            var asProvider = string.Equals(@as, "provider", StringComparison.OrdinalIgnoreCase);
            var result = await handler.ListAsync(asProvider, filter, page ?? 1, pageSize ?? 20, ct, active);
            return result.IsSuccess
                ? Results.Ok(new BookingPage(await labeler.ApplyAsync(result.Value.Items, lang, ct), result.Value.Total, page ?? 1, pageSize ?? 20))
                : result.Failure!.ToProblem();
        }).WithName("ListMyBookings");

        bookings.MapGet("/{id:guid}", async (Guid id, string? lang, BookingLifecycleHandler handler, BookingLabeler labeler, BookingExtras extras, CancellationToken ct) =>
        {
            var result = await handler.GetAsync(id, ct);
            return result.IsSuccess
                ? Results.Ok(await extras.ApplyAsync((await labeler.ApplyAsync([result.Value!], lang, ct))[0], ct))
                : result.Failure!.ToProblem();
        }).WithName("GetBooking");

        bookings.MapGet("/{id:guid}/quotation", async (Guid id, BookingLifecycleHandler handler, CancellationToken ct) =>
            (await handler.GetQuotationAsync(id, ct)).ToOk()).WithName("GetQuotation");

        // ---------- Provider steps ----------
        bookings.MapGet("/{id:guid}/quotation/check", async (Guid id, DateTimeOffset start, DateTimeOffset end, BookingLifecycleHandler handler, CancellationToken ct) =>
            (await handler.CheckQuotationAsync(id, start, end, ct)).ToOk()).RequireAuthorization(Policies.Provider).WithName("CheckQuotation");

        bookings.MapPost("/{id:guid}/accept", async (Guid id, BookingLifecycleHandler handler, CancellationToken ct) =>
            (await handler.AcceptAsync(id, ct)).ToOk()).RequireAuthorization(Policies.Provider).WithName("AcceptBooking");

        bookings.MapPost("/{id:guid}/decline", async (Guid id, ReasonBody body, BookingLifecycleHandler handler, CancellationToken ct) =>
            (await handler.DeclineAsync(id, body.Reason ?? string.Empty, ct)).ToOk()).RequireAuthorization(Policies.Provider).WithName("DeclineBooking");

        bookings.MapPost("/{id:guid}/quotation", async (Guid id, QuotationBody body, BookingLifecycleHandler handler, CancellationToken ct) =>
            (await handler.SendQuotationAsync(id, new SendQuotationCommand(body.Lines ?? [], body.ValidUntil, body.Note, body.ProposedStart, body.ProposedEnd), ct)).ToOk())
            .RequireAuthorization(Policies.Provider).WithName("SendQuotation");

        // ---------- Extra work found during the job ----------
        bookings.MapGet("/{id:guid}/extra-work", async (Guid id, ExtraWorkHandler handler, CancellationToken ct) =>
            (await handler.ListAsync(id, ct)).ToOk()).RequireAuthorization().WithName("ListExtraWork");

        bookings.MapPost("/{id:guid}/extra-work", async (Guid id, ExtraWorkBody body, ExtraWorkHandler handler, CancellationToken ct) =>
            (await handler.AskAsync(id, body.Description, body.Labor, body.Parts, ct)).ToOk()).RequireAuthorization(Policies.Provider).WithName("AskExtraWork");

        var extra = v1.MapGroup("/extra-work").WithTags("Bookings");

        extra.MapPost("/{id:guid}/withdraw", async (Guid id, ExtraWorkHandler handler, CancellationToken ct) =>
            (await handler.WithdrawAsync(id, ct)).ToOk()).RequireAuthorization(Policies.Provider).WithName("WithdrawExtraWork");

        extra.MapPost("/{id:guid}/decline", async (Guid id, ExtraWorkHandler handler, CancellationToken ct) =>
            (await handler.DeclineAsync(id, ct)).ToOk()).RequireAuthorization(Policies.Customer).WithName("DeclineExtraWork");

        bookings.MapPost("/{id:guid}/coming", async (Guid id, BookingLifecycleHandler handler, CancellationToken ct) =>
            (await handler.ConfirmComingAsync(id, ct)).ToOk()).RequireAuthorization(Policies.Provider).WithName("ConfirmComing");

        bookings.MapPost("/{id:guid}/start", async (Guid id, BookingLifecycleHandler handler, CancellationToken ct) =>
            (await handler.StartAsync(id, ct)).ToOk()).RequireAuthorization(Policies.Provider).WithName("StartJob");

        bookings.MapPost("/{id:guid}/done", async (Guid id, BookingLifecycleHandler handler, CancellationToken ct) =>
            (await handler.MarkDoneAsync(id, ct)).ToOk()).RequireAuthorization(Policies.Provider).WithName("MarkJobDone");

        // ---------- Customer steps ----------
        bookings.MapPost("/{id:guid}/quotation/{versionId:guid}/decision", async (Guid id, Guid versionId, DecisionOnQuotationBody body, BookingLifecycleHandler handler, CancellationToken ct) =>
            (await handler.DecideQuotationAsync(id, versionId, body.Decision, ct)).ToOk()).RequireAuthorization(Policies.Customer).WithName("DecideQuotation");

        bookings.MapPost("/{id:guid}/came", async (Guid id, BookingLifecycleHandler handler, CancellationToken ct) =>
            (await handler.CameAsync(id, ct)).ToOk()).RequireAuthorization(Policies.Customer).WithName("ProviderCame");

        bookings.MapPost("/{id:guid}/confirm", async (Guid id, BookingLifecycleHandler handler, CancellationToken ct) =>
            (await handler.ConfirmAsync(id, ct)).ToOk()).RequireAuthorization(Policies.Customer).WithName("ConfirmJob");

        // ---------- Customer: review the finished job ----------
        bookings.MapGet("/{id:guid}/review", async (Guid id, ReviewHandler handler, CancellationToken ct) =>
            (await handler.GetForBookingAsync(id, ct)).ToOk()).RequireAuthorization(Policies.Customer).WithName("GetBookingReview");

        bookings.MapPost("/{id:guid}/review", async (Guid id, ReviewRequest body, ReviewHandler handler, CancellationToken ct) =>
        {
            var result = await handler.PostAsync(id, body, ct);
            return result.IsSuccess ? Results.Created($"/api/v1/bookings/{id}/review", result.Value) : result.Failure!.ToProblem();
        }).RequireAuthorization(Policies.Customer).WithName("ReviewJob");

        // ---------- Either side, until payment ----------
        // Before payment the booking just ends; after payment the refund rules apply (see BookingMoneyHandler).
        bookings.MapPost("/{id:guid}/cancel", async (Guid id, ReasonBody body, CamCare.Application.Features.MoneySafety.BookingMoneyHandler handler, CancellationToken ct) =>
            (await handler.CancelAsync(id, body.Reason ?? string.Empty, ct)).ToOk()).WithName("CancelBooking");

        return v1;
    }
}
