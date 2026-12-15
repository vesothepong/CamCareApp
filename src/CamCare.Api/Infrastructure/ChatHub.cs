using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using CamCare.Application.Abstractions;

namespace CamCare.Api.Infrastructure;

/// <summary>
/// Live chat delivery at /hubs/chat. The app connects with its access token (as the access_token query value, since
/// WebSockets cannot send headers) and receives "message" and "read" events. Sending goes through the REST routes,
/// so every message is checked and saved before anyone sees it.
/// </summary>
[Authorize]
public sealed class ChatHub : Hub
{
    public const string Path = "/hubs/chat";
}

/// <summary>SignalR addresses users by the same id the API uses: the token's subject.</summary>
public sealed class SubjectUserIdProvider : IUserIdProvider
{
    public string? GetUserId(HubConnectionContext connection) =>
        connection.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? connection.User.FindFirstValue("sub");
}

public sealed class SignalRChatNotifier(IHubContext<ChatHub> hub) : IChatNotifier
{
    public Task MessageSentAsync(IReadOnlyCollection<Guid> userIds, object message, CancellationToken cancellationToken) =>
        hub.Clients.Users(userIds.Select(id => id.ToString()).ToList()).SendAsync("message", message, cancellationToken);

    public Task MessagesReadAsync(Guid userId, object receipt, CancellationToken cancellationToken) =>
        hub.Clients.User(userId.ToString()).SendAsync("read", receipt, cancellationToken);
}
