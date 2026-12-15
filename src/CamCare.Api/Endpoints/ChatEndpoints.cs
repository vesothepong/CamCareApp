using CamCare.Api.Infrastructure;
using CamCare.Application.Features.Chat;
using CamCare.Domain.Auth;

namespace CamCare.Api.Endpoints;

public sealed record MessageBody(string Body);

/// <summary>
/// Chat between a customer and a provider. Only the two people in a chat can see it; anyone else gets 404.
/// New messages and read receipts are also pushed live over the SignalR hub at /hubs/chat.
/// </summary>
public static class ChatEndpoints
{
    public static RouteGroupBuilder MapChatEndpoints(this RouteGroupBuilder v1)
    {
        v1.MapPost("/bookings/{id:guid}/conversation", async (Guid id, ChatHandler handler, CancellationToken ct) =>
            (await handler.OpenForBookingAsync(id, ct)).ToOk()).WithTags("Chat").WithName("OpenBookingChat");

        v1.MapPost("/providers/{id:guid}/conversation", async (Guid id, ChatHandler handler, CancellationToken ct) =>
            (await handler.OpenEnquiryAsync(id, ct)).ToOk()).RequireAuthorization(Policies.Customer).WithTags("Chat").WithName("OpenEnquiryChat");

        var chats = v1.MapGroup("/conversations").WithTags("Chat");

        chats.MapGet("", async (int? page, int? pageSize, ChatHandler handler, CancellationToken ct) =>
            (await handler.ListAsync(page ?? 1, pageSize ?? 20, ct)).ToOk()).WithName("ListChats");

        chats.MapGet("/{id:guid}/messages", async (Guid id, DateTimeOffset? before, int? limit, ChatHandler handler, CancellationToken ct) =>
            (await handler.GetMessagesAsync(id, before, limit ?? 30, ct)).ToOk()).WithName("ListMessages");

        chats.MapPost("/{id:guid}/messages", async (Guid id, MessageBody body, ChatHandler handler, CancellationToken ct) =>
            (await handler.SendAsync(id, body.Body ?? string.Empty, ct)).ToOk()).WithName("SendMessage");

        chats.MapPost("/{id:guid}/read", async (Guid id, ChatHandler handler, CancellationToken ct) =>
            (await handler.MarkReadAsync(id, ct)).ToOk()).WithName("MarkChatRead");

        return v1;
    }
}
