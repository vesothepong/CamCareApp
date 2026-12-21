using CamCare.Api.Infrastructure;
using CamCare.Application.Features.Alerts;
using CamCare.Application.Features.Bookings;
using CamCare.Domain.Auth;

namespace CamCare.Api.Endpoints;

/// <summary>The bell (in-app alerts), Telegram alerts, and other providers to try when a request ends without a job.</summary>
public static class AlertEndpoints
{
    public static RouteGroupBuilder MapAlertEndpoints(this RouteGroupBuilder v1)
    {
        var inbox = v1.MapGroup("/notifications").WithTags("Alerts").RequireAuthorization();

        inbox.MapGet("/", async (int? page, int? pageSize, NotificationInboxHandler handler, CancellationToken ct) =>
            (await handler.ListAsync(page ?? 1, pageSize ?? 20, ct)).ToOk()).WithName("ListNotifications");

        inbox.MapPost("/read-all", async (NotificationInboxHandler handler, CancellationToken ct) =>
            (await handler.MarkReadAsync(null, ct)).ToOk()).WithName("ReadAllNotifications");

        inbox.MapPost("/{id:guid}/read", async (Guid id, NotificationInboxHandler handler, CancellationToken ct) =>
            (await handler.MarkReadAsync(id, ct)).ToOk()).WithName("ReadNotification");

        var telegram = v1.MapGroup("/me/telegram").WithTags("Alerts").RequireAuthorization();

        telegram.MapGet("/", async (TelegramLinkHandler handler, CancellationToken ct) =>
            (await handler.GetAsync(ct)).ToOk()).WithName("GetTelegramAlerts");

        telegram.MapPost("/link", async (TelegramLinkHandler handler, CancellationToken ct) =>
            (await handler.CreateLinkAsync(ct)).ToOk()).WithName("CreateTelegramLink");

        telegram.MapDelete("/", async (TelegramLinkHandler handler, CancellationToken ct) =>
            (await handler.UnlinkAsync(ct)).ToOk()).WithName("UnlinkTelegram");

        v1.MapGet("/bookings/{id:guid}/alternatives", async (Guid id, BookingAlternativesHandler handler, CancellationToken ct) =>
            (await handler.GetAsync(id, ct)).ToOk()).WithTags("Bookings").RequireAuthorization(Policies.Customer).WithName("BookingAlternatives");

        return v1;
    }
}
