using CamCare.Api.Infrastructure;
using CamCare.Application.Abstractions;
using CamCare.Application.Common;
using CamCare.Application.Features.Chat;
using CamCare.Domain.Auth;
using Microsoft.AspNetCore.Mvc;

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

        // A photo as multipart/form-data: "photo" (JPEG or PNG, at most 5 MB) and an optional "caption".
        chats.MapPost("/{id:guid}/photos", (Guid id, IFormFile? photo, [FromForm] string? caption, ChatHandler handler, CancellationToken ct) =>
            WithPhotoAsync(photo, bytes => handler.SendPhotoAsync(id, bytes, caption, ct), ct)).DisableAntiforgery().WithName("SendPhoto");

        // A photo of the problem with a price request: up to 3, shown in the chat and on the booking.
        v1.MapPost("/bookings/{id:guid}/photos", (Guid id, IFormFile? photo, ChatHandler handler, CancellationToken ct) =>
            WithPhotoAsync(photo, bytes => handler.AddRequestPhotoAsync(id, bytes, ct), ct)).RequireAuthorization(Policies.Customer).DisableAntiforgery().WithTags("Bookings").WithName("AddRequestPhoto");

        chats.MapPost("/{id:guid}/read", async (Guid id, ChatHandler handler, CancellationToken ct) =>
            (await handler.MarkReadAsync(id, ct)).ToOk()).WithName("MarkChatRead");

        // Development only (no R2): serves files from the local folder through signed links that expire.
        v1.MapGet("/files/{**key}", (string key, string? expires, string? sig, IServiceProvider services) =>
            services.GetService<ISignedFileReader>()?.Open(key, expires, sig) is { } file
                ? Results.File(file.Path, file.ContentType)
                : Results.NotFound())
            .AllowAnonymous().ExcludeFromDescription();

        return v1;
    }

    /// <summary>Reads the form field 'photo' (at most 5 MB) and hands its bytes on. The handler checks what is in it.</summary>
    private static async Task<IResult> WithPhotoAsync(IFormFile? photo, Func<byte[], Task<Result<MessageView>>> send, CancellationToken ct)
    {
        if (photo is null || photo.Length == 0)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["photo"] = ["Attach a photo as the form field 'photo'."] });
        }

        if (photo.Length > PhotoCleaner.MaxBytes)
        {
            return Results.Problem(statusCode: StatusCodes.Status413PayloadTooLarge, title: "A photo can be at most 5 MB.", extensions: new Dictionary<string, object?> { ["code"] = "photo.too_large" });
        }

        using var buffer = new MemoryStream((int)photo.Length);
        await photo.CopyToAsync(buffer, ct);
        return (await send(buffer.ToArray())).ToOk();
    }
}
