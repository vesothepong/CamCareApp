// Step 1 (alerts): the Telegram Bot API client against fake Telegram answers. Self-check only: the harness fakes Telegram whole.
using CamCare.Application.Features.Alerts;

internal static class AlertClientChecks
{
    /// <summary>The Telegram client against fake Telegram answers: what it reads, what it sends, and how it reads refusals.</summary>
    public static void RunClient(Action<string, Func<bool>> check)
    {
        var ct = CancellationToken.None;
        const string token = "123456:ABCDEFGHIJKLMNOPQRSTUVWXYZabcdef1234";
        var asked = new List<(string Path, string Body)>();
        HttpResponseMessage Json(System.Net.HttpStatusCode status, string json) =>
            new(status) { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") };
        var answers = new Queue<HttpResponseMessage>();
        var api = new CamCare.Infrastructure.Alerts.TelegramBotApi(token, new FakeHttp(async request =>
        {
            asked.Add((request.RequestUri!.AbsolutePath, request.Content is null ? "" : await request.Content.ReadAsStringAsync()));
            return answers.Dequeue();
        }));

        answers.Enqueue(Json(System.Net.HttpStatusCode.OK, """
            {"ok":true,"result":[
              {"update_id":41,"message":{"message_id":1,"chat":{"id":5001,"type":"private"},"text":"/start abc"}},
              {"update_id":42,"message":{"message_id":2,"chat":{"id":-100,"type":"group"},"text":"hi all"}},
              {"update_id":43,"message":{"message_id":3,"chat":{"id":5001,"type":"private"},"sticker":{}}}
            ]}
            """));
        var updates = api.GetUpdatesAsync(41, 25, ct).Result;
        check("the bot reads private messages and skips group chats", () =>
            updates.Count == 3 && updates[0] == new TelegramUpdate(41, 5001, "/start abc") && updates[1].ChatId == 0 && updates[2] == new TelegramUpdate(43, 5001, null));
        check("updates are asked for with the bot's address and a long-poll wait", () =>
            asked[0].Path == "/bot" + token + "/getUpdates" && asked[0].Body.Contains("\"offset\":41", StringComparison.Ordinal) && asked[0].Body.Contains("\"timeout\":25", StringComparison.Ordinal));

        answers.Enqueue(Json(System.Net.HttpStatusCode.OK, """{"ok":true,"result":{}}"""));
        check("an alert is sent as plain text to the chat", () =>
            api.SendAsync(5001, "Paid: AC cleaning", ct).Result == TelegramSendResult.Sent
            && asked[^1].Path.EndsWith("/sendMessage", StringComparison.Ordinal) && asked[^1].Body.Contains("\"chat_id\":5001", StringComparison.Ordinal)
            && !asked[^1].Body.Contains("parse_mode", StringComparison.Ordinal));
        answers.Enqueue(Json(System.Net.HttpStatusCode.Forbidden, """{"ok":false,"error_code":403,"description":"Forbidden: bot was blocked by the user"}"""));
        check("a person who blocked the bot is recognised", () => api.SendAsync(5001, "x", ct).Result == TelegramSendResult.Blocked);
        answers.Enqueue(Json(System.Net.HttpStatusCode.BadRequest, """{"ok":false,"error_code":400,"description":"Bad Request: chat not found"}"""));
        check("a chat that no longer exists counts as blocked", () => api.SendAsync(5001, "x", ct).Result == TelegramSendResult.Blocked);
        answers.Enqueue(Json(System.Net.HttpStatusCode.BadRequest, """{"ok":false,"error_code":400,"description":"Bad Request: message is too long"}"""));
        check("a message Telegram refuses is skipped", () => api.SendAsync(5001, "x", ct).Result == TelegramSendResult.Rejected);
        answers.Enqueue(Json(System.Net.HttpStatusCode.TooManyRequests, """{"ok":false,"error_code":429,"parameters":{"retry_after":3}}"""));
        check("being slowed down means try again later", () => api.SendAsync(5001, "x", ct).Result == TelegramSendResult.Failed);
        var offline = new CamCare.Infrastructure.Alerts.TelegramBotApi(token, new FakeHttp(_ => throw new HttpRequestException("no network")));
        check("no internet means try again later, without an error", () => offline.SendAsync(5001, "x", ct).Result == TelegramSendResult.Failed);
        answers.Enqueue(Json(System.Net.HttpStatusCode.Unauthorized, """{"ok":false,"error_code":401,"description":"Unauthorized"}"""));
        check("a wrong token stops polling with an error that does not show the token", () =>
        {
            try
            {
                api.GetUpdatesAsync(0, 25, ct).Wait();
                return false;
            }
            catch (AggregateException ex) when (ex.InnerException is CamCare.Infrastructure.Alerts.TelegramApiException e)
            {
                return e.Status == 401 && !e.Message.Contains(token, StringComparison.Ordinal);
            }
        });
        check("a bot token from @BotFather is recognised, other text is not", () =>
            CamCare.Infrastructure.Alerts.TelegramBotApi.LooksLikeToken(token)
            && !CamCare.Infrastructure.Alerts.TelegramBotApi.LooksLikeToken("camcare_bot")
            && !CamCare.Infrastructure.Alerts.TelegramBotApi.LooksLikeToken("123456:short")
            && !CamCare.Infrastructure.Alerts.TelegramBotApi.LooksLikeToken("12a456:ABCDEFGHIJKLMNOPQRSTUVWXYZabcdef1234"));
    }
}
