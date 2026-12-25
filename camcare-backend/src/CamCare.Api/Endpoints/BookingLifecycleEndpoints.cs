using CamCare.Api.Infrastructure;
using CamCare.Application.Features.Bookings;
using CamCare.Application.Features.Reviews;
using CamCare.Domain;
using CamCare.Domain.Auth;

namespace CamCare.Api.Endpoints;

public sealed record ReasonBody(string Reason);

/// <summary><c>Reason</c> is needed to change a visit that is already booked.</summary>
public sealed record VisitBody(DateTimeOffset Start, DateTimeOffset End, string? Reason);

/// <summary><c>Start</c> is the time the customer saw, so they never accept one that was changed a moment ago.</summary>
public sealed record VisitAnswerBody(DateTimeOffset Start, bool Accept);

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
        bookings.MapGet("", async (string? @as, string? status, int? page, int? pageSize, string? lang, BookingLifecycleHandler handler, BookingLabeler labeler, CancellationToken ct) =>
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
            var result = await handler.ListAsync(asProvider, filter, page ?? 1, pageSize ?? 20, ct);
            return result.IsSuccess
                ? Results.Ok(new BookingPage(await labeler.ApplyAsync(result.Value.Items, lang, ct), result.Value.Total, page ?? 1, pageSize ?? 20))
                : result.Failure!.ToProblem();
        }).WithName("ListMyBookings");

        bookings.MapGet("/{id:guid}", async (Guid id, string? lang, BookingLifecycleHandler handler, BookingLabeler labeler, CancellationToken ct) =>
        {
            var result = await handler.GetAsync(id, ct);
            return result.IsSuccess ? Results.Ok((await labeler.ApplyAsync([result.Value!], lang, ct))[0]) : result.Failure!.ToProblem();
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

        bookings.MapPost("/{id:guid}/inspection", async (Guid id, VisitBody body, BookingLifecycleHandler handler, CancellationToken ct) =>
            (await handler.ScheduleInspectionAsync(id, body.Start, body.End, body.Reason, ct)).ToOk()).RequireAuthorization(Policies.Provider).WithName("ScheduleInspection");

        bookings.MapPost("/{id:guid}/visit/answer", async (Guid id, VisitAnswerBody body, BookingLifecycleHandler handler, CancellationToken ct) =>
            (await handler.AnswerVisitAsync(id, body.Start, body.Accept, ct)).ToOk()).RequireAuthorization(Policies.Customer).WithName("AnswerVisitTime");

        bookings.MapPost("/{id:guid}/quotation", async (Guid id, QuotationBody body, BookingLifecycleHandler handler, CancellationToken ct) =>
            (await handler.SendQuotationAsync(id, new SendQuotationCommand(body.Lines ?? [], body.ValidUntil, body.Note, body.ProposedStart, body.ProposedEnd), ct)).ToOk())
            .RequireAuthorization(Policies.Provider).WithName("SendQuotation");

        bookings.MapPost("/{id:guid}/start", async (Guid id, BookingLifecycleHandler handler, CancellationToken ct) =>
            (await handler.StartAsync(id, ct)).ToOk()).RequireAuthorization(Policies.Provider).WithName("StartJob");

        bookings.MapPost("/{id:guid}/done", async (Guid id, BookingLifecycleHandler handler, CancellationToken ct) =>
            (await handler.MarkDoneAsync(id, ct)).ToOk()).RequireAuthorization(Policies.Provider).WithName("MarkJobDone");

        // ---------- Customer steps ----------
        bookings.MapPost("/{id:guid}/quotation/{versionId:guid}/decision", async (Guid id, Guid versionId, DecisionOnQuotationBody body, BookingLifecycleHandler handler, CancellationToken ct) =>
            (await handler.DecideQuotationAsync(id, versionId, body.Decision, ct)).ToOk()).RequireAuthorization(Policies.Customer).WithName("DecideQuotation");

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
