using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CamCare.Application.Features.Alerts;

namespace CamCare.Infrastructure.Alerts;

/// <summary>Thrown when Telegram refuses the bot itself (wrong token, or another program is reading the same bot).</summary>
internal sealed class TelegramApiException(int status) : Exception($"Telegram answered {status}.")
{
    public int Status { get; } = status;
}

/// <summary>
/// The Telegram Bot API over HTTPS (https://core.telegram.org/bots/api). The token is part of every address, so this
/// client has no request logging, and errors never include an address.
/// </summary>
internal sealed class TelegramBotApi : ITelegramApi, IDisposable
{
    private static readonly string[] MessagesOnly = ["message"];

    private readonly HttpClient _http;
    private readonly string _token;

    public TelegramBotApi(string token, HttpMessageHandler? handler = null)
    {
        _token = token;
        _http = new HttpClient(handler ?? new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
        {
            BaseAddress = new Uri("https://api.telegram.org/"),
            // Long polling waits up to 25 seconds for news, so the timeout is longer than that.
            Timeout = TimeSpan.FromSeconds(40),
        };
    }

    public async Task<IReadOnlyList<TelegramUpdate>> GetUpdatesAsync(long offset, int timeoutSeconds, CancellationToken cancellationToken)
    {
        using var response = await _http.PostAsJsonAsync(Method("getUpdates"), new { offset, timeout = timeoutSeconds, allowed_updates = MessagesOnly }, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new TelegramApiException((int)response.StatusCode);
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var updates = new List<TelegramUpdate>();
        foreach (var update in document.RootElement.GetProperty("result").EnumerateArray())
        {
            var id = update.GetProperty("update_id").GetInt64();

            // Only private chats with the bot count; anything else (groups, channels, edits) is skipped but still confirmed.
            if (update.TryGetProperty("message", out var message)
                && message.TryGetProperty("chat", out var chat)
                && chat.TryGetProperty("type", out var type) && type.GetString() == "private")
            {
                var text = message.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
                updates.Add(new TelegramUpdate(id, chat.GetProperty("id").GetInt64(), text));
            }
            else
            {
                updates.Add(new TelegramUpdate(id, 0, null));
            }
        }

        return updates;
    }

    public async Task<TelegramSendResult> SendAsync(long chatId, string text, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await _http.PostAsJsonAsync(
                Method("sendMessage"),
                new { chat_id = chatId, text, link_preview_options = new { is_disabled = true } },
                cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                return TelegramSendResult.Sent;
            }

            if (response.StatusCode == HttpStatusCode.Forbidden)
            {
                return TelegramSendResult.Blocked;
            }

            if (response.StatusCode == HttpStatusCode.BadRequest)
            {
                var body = await response.Content.ReadAsStringAsync(cancellationToken);
                return body.Contains("chat not found", StringComparison.OrdinalIgnoreCase) ? TelegramSendResult.Blocked : TelegramSendResult.Rejected;
            }

            return TelegramSendResult.Failed;
        }
        catch (HttpRequestException)
        {
            return TelegramSendResult.Failed;
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return TelegramSendResult.Failed;
        }
    }

    /// <summary>A @BotFather token is digits, a colon, then at least 30 letters, digits, "_" or "-".</summary>
    public static bool LooksLikeToken(string token)
    {
        var colon = token.IndexOf(':', StringComparison.Ordinal);
        return colon >= 5
            && token[..colon].All(char.IsAsciiDigit)
            && token.Length - colon - 1 >= 30
            && token[(colon + 1)..].All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');
    }

    public void Dispose() => _http.Dispose();

    // "./" first: the token has a colon, and without it "bot123:..." would read as an address of its own.
    private Uri Method(string name) => new($"./bot{_token}/{name}", UriKind.Relative);
}

/// <summary>Used when no bot is set up: nothing is read or sent.</summary>
internal sealed class NoTelegramApi : ITelegramApi
{
    public Task<IReadOnlyList<TelegramUpdate>> GetUpdatesAsync(long offset, int timeoutSeconds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<TelegramUpdate>>([]);

    public Task<TelegramSendResult> SendAsync(long chatId, string text, CancellationToken cancellationToken) => Task.FromResult(TelegramSendResult.Failed);
}
