using System.Net;
using CamCare.Application.Abstractions;
using CamCare.Application.Payments;
using CamCare.Infrastructure.Payments;

internal static class PaymentChecks
{
    public static void Run(Action<string, Func<bool>> check, Func<Action, string, bool> throws, DateTimeOffset now)
    {
        KhqrRequest Request(decimal amount = 25m, string currency = "USD") =>
            new("camcare@aclb", "CamCare", "Phnom Penh", amount, currency, "CC-1000", "CamCare", "App", now, now.AddMinutes(15));

        // ---- KHQR ----
        check("CRC16 of '123456789' is 29B1 (the standard CCITT-FALSE test value)", () => Khqr.Crc16("123456789") == 0x29B1);

        check("a KHQR code ends with a correct CRC", () => Khqr.HasValidCrc(Khqr.Build(Request()).Payload));

        check("changing one character breaks the CRC", () =>
        {
            var payload = Khqr.Build(Request()).Payload;
            var changed = payload.Replace("25.00", "26.00", StringComparison.Ordinal);
            return changed != payload && !Khqr.HasValidCrc(changed);
        });

        check("a KHQR code has the expected fields", () =>
        {
            var f = Khqr.Parse(Khqr.Build(Request()).Payload);
            var account = Khqr.Parse(f["29"]);
            var extra = Khqr.Parse(f["62"]);
            var times = Khqr.Parse(f["99"]);
            return f["00"] == "01" && f["01"] == "12" && account["00"] == "camcare@aclb"
                && f["53"] == "840" && f["54"] == "25.00" && f["58"] == "KH"
                && f["59"] == "CamCare" && f["60"] == "Phnom Penh"
                && extra["01"] == "CC-1000" && extra["03"] == "CamCare" && extra["07"] == "App"
                && times["00"] == now.ToUnixTimeMilliseconds().ToString(System.Globalization.CultureInfo.InvariantCulture)
                && times["01"] == now.AddMinutes(15).ToUnixTimeMilliseconds().ToString(System.Globalization.CultureInfo.InvariantCulture)
                && f.ContainsKey("63");
        });

        check("the MD5 is 32 lowercase hex characters and matches the payload", () =>
        {
            var code = Khqr.Build(Request());
#pragma warning disable CA5351 // Bakong identifies codes by MD5; this only checks that value.
            var expected = Convert.ToHexStringLower(System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes(code.Payload)));
#pragma warning restore CA5351
            return code.Md5.Length == 32 && code.Md5 == expected;
        });

        check("the same request gives the same code", () => Khqr.Build(Request()) == Khqr.Build(Request()));
        check("a different amount gives a different MD5", () => Khqr.Build(Request(25m)).Md5 != Khqr.Build(Request(26m)).Md5);
        check("riel uses currency 116 and whole numbers", () =>
        {
            var f = Khqr.Parse(Khqr.Build(Request(100000m, "KHR")).Payload);
            return f["53"] == "116" && f["54"] == "100000";
        });

        check("riel with decimals is refused", () => throws(() => Khqr.Build(Request(100.5m, "KHR")), "khqr.amount"));
        check("a zero amount is refused", () => throws(() => Khqr.Build(Request(0m)), "khqr.amount"));
        check("euro is refused", () => throws(() => Khqr.Build(Request(5m, "EUR")), "khqr.currency"));
        check("an account without @bank is refused", () => throws(() => Khqr.Build(Request() with { BakongAccountId = "camcare" }), "khqr.account"));
        check("a merchant name over 25 characters is refused", () => throws(() => Khqr.Build(Request() with { MerchantName = new string('A', 26) }), "khqr.text"));
        check("a Khmer merchant name is refused in the English field", () => throws(() => Khqr.Build(Request() with { MerchantName = "ខេមឃែរ" }), "khqr.text"));
        check("an expiry before creation is refused", () => throws(() => Khqr.Build(Request() with { ExpiresAt = now }), "khqr.expiry"));

        // ---- Bakong client ----
        const string paidJson = """
            {"responseCode":0,"responseMessage":"Getting transaction successfully.","errorCode":null,
             "data":{"hash":"8465d722d7d5065f2886e2a8ac4dd7b4c19b5f2cd8b1e4a2b5c9f1e3d7a6b5c4","fromAccountId":"dara@aclb","toAccountId":"camcare@aclb",
                     "currency":"USD","amount":25,"description":"","createdDateMs":1765790000000,"acknowledgedDateMs":1765790001000}}
            """;
        check("Bakong 'found' answer: paid, with hash, amount, currency and receiving account", () =>
        {
            var r = BakongKhqrGateway.Parse(paidJson);
            return r.Paid && r.TransactionRef!.StartsWith("8465d722", StringComparison.Ordinal) && r.Amount == 25.00m
                && r.Currency == "USD" && r.ToAccount == "camcare@aclb" && r.RawJson == paidJson;
        });
        check("Bakong amount 25.5 is read as 25.50", () =>
            BakongKhqrGateway.Parse("""{"responseCode":0,"data":{"hash":"h","currency":"usd","amount":25.5}}""") is { Amount: 25.50m, Currency: "USD" });
        check("Bakong errorCode 1 (not found) means not paid yet", () =>
            !BakongKhqrGateway.Parse("""{"responseCode":1,"responseMessage":"Transaction could not be found. Please check and try again.","errorCode":1,"data":null}""").Paid);
        check("any other Bakong error means 'could not tell', not 'unpaid'", () =>
            Unavailable(() => BakongKhqrGateway.Parse("""{"responseCode":1,"responseMessage":"Unauthorized","errorCode":6,"data":null}""")));
        check("an answer that is not JSON means 'could not tell'", () => Unavailable(() => BakongKhqrGateway.Parse("<html>blocked</html>")));

        string? seenPath = null, seenAuth = null, seenBody = null;
        var fake = new FakeHttp(async request =>
        {
            seenPath = request.Method + " " + request.RequestUri!.AbsolutePath;
            seenAuth = request.Headers.Authorization?.ToString();
            seenBody = await request.Content!.ReadAsStringAsync();
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(paidJson) };
        });
        var client = new BakongKhqrGateway(new HttpClient(fake) { BaseAddress = new Uri(BakongKhqrGateway.DefaultBaseUrl) }, "secret-token");
        var md5 = new string('a', 32);
        check("the client posts the MD5 to /v1/check_transaction_by_md5 with the bearer token", () =>
            client.CheckAsync(md5, CancellationToken.None).Result.Paid
            && seenPath == "POST /v1/check_transaction_by_md5" && seenAuth == "Bearer secret-token" && seenBody == "{\"md5\":\"" + md5 + "\"}");

        BakongKhqrGateway Answering(HttpStatusCode status) =>
            new(new HttpClient(new FakeHttp(_ => Task.FromResult(new HttpResponseMessage(status)))) { BaseAddress = new Uri(BakongKhqrGateway.DefaultBaseUrl) }, "t");
        check("a refused token (401) is reported as 'Bakong unavailable', never as unpaid", () =>
            Unavailable(() => Answering(HttpStatusCode.Unauthorized).CheckAsync(md5, CancellationToken.None).GetAwaiter().GetResult()));
        check("a Bakong outage (503) is reported as 'Bakong unavailable'", () =>
            Unavailable(() => Answering(HttpStatusCode.ServiceUnavailable).CheckAsync(md5, CancellationToken.None).GetAwaiter().GetResult()));
        var offline = new BakongKhqrGateway(new HttpClient(new FakeHttp(_ => throw new HttpRequestException("no network"))) { BaseAddress = new Uri(BakongKhqrGateway.DefaultBaseUrl) }, "t");
        check("no network is reported as 'Bakong unavailable'", () => Unavailable(() => offline.CheckAsync(md5, CancellationToken.None).GetAwaiter().GetResult()));

        // ---- Bakong's daily limit ----
        var ct = CancellationToken.None;
        var limitClock = new MarketClock(new DateTimeOffset(2026, 12, 23, 2, 0, 0, TimeSpan.Zero));
        var asked = new CountingGateway();
        using var paced = new PacedKhqrGateway(asked, limitClock, 100);
        paced.EnsureReadyAsync(ct).Wait();
        for (var second = 0; second < 600; second += 3)
        {
            paced.CheckAsync(md5, false, ct).Wait();
            limitClock.Advance(TimeSpan.FromSeconds(3));
        }

        paced.CheckAsync(md5, true, ct).Wait();
        check("a code nobody pays, watched every 3 seconds for 10 minutes, costs at most 18 Bakong requests", () => asked.Count is >= 12 and <= 18 && paced.UsedToday == asked.Count);
        check("between requests the answer is 'not asked', which never closes a payment", () => !paced.CheckAsync(new string('b', 32), false, ct).Result.Asked);
        var other = new string('c', 32);
        paced.CheckAsync(other, false, ct).Wait();
        asked.PaidMd5 = other;
        limitClock.Advance(TimeSpan.FromSeconds(15));
        check("a payment is seen at the next request, and then remembered", () =>
        {
            var seen = paced.CheckAsync(other, false, ct).Result;
            var count = asked.Count;
            return seen.Paid && paced.CheckAsync(other, false, ct).Result.Paid && asked.Count == count;
        });
        check("a second code soon after costs nothing extra to give", () =>
        {
            var count = asked.Count;
            paced.EnsureReadyAsync(ct).Wait();
            return asked.Count == count;
        });

        var small = new CountingGateway();
        using var tight = new PacedKhqrGateway(small, limitClock, 22);
        tight.EnsureReadyAsync(ct).Wait();
        tight.CheckAsync(md5, true, ct).Wait();
        tight.CheckAsync(md5, true, ct).Wait();
        check("with fewer than 20 requests left no new code is given, but waiting payments are still checked", () =>
            Unavailable(() => { tight.EnsureReadyAsync(ct).GetAwaiter().GetResult(); return 0; }) && tight.CheckAsync(md5, true, ct).Result.Asked);
        for (var i = tight.UsedToday; i < 22; i++) { tight.CheckAsync(md5, true, ct).Wait(); }
        check("at the limit Bakong is not asked any more, and the payment stays pending", () =>
            Unavailable(() => tight.CheckAsync(md5, true, ct).GetAwaiter().GetResult()) && small.Count == 22);
        limitClock.Advance(TimeSpan.FromDays(1));
        check("the next day it works again", () => { tight.EnsureReadyAsync(ct).Wait(); return tight.UsedToday == 1; });

        var broken = new CountingGateway { Down = true };
        var reasons = new List<string>();
        using var waiting = new PacedKhqrGateway(broken, limitClock, 100, reasons.Add);
        for (var i = 0; i < 360; i++)
        {
            Unavailable(() => waiting.CheckAsync(md5, true, ct).GetAwaiter().GetResult());
            limitClock.Advance(TimeSpan.FromSeconds(10));
        }

        check("a wrong token or an outage for an hour uses at most 16 requests", () => broken.Count is > 5 and <= 16);
        check("the log is told why, once for each failed request", () => reasons.Count == broken.Count && reasons.TrueForAll(r => r.Length > 0));
    }

    private static bool Unavailable(Func<object> action)
    {
        try { action(); return false; }
        catch (GatewayUnavailableException) { return true; }
    }
}

internal sealed class CountingGateway : IKhqrGateway
{
    public int Count { get; private set; }
    public bool Down { get; init; }
    public string? PaidMd5 { get; set; }

    public Task<GatewayCheck> CheckAsync(string md5, CancellationToken cancellationToken)
    {
        Count++;
        return Down ? throw new GatewayUnavailableException("test: refused")
            : Task.FromResult(md5 == PaidMd5 ? new GatewayCheck(true, "h", 1m, "USD") : GatewayCheck.NotPaid);
    }
}

internal sealed class FakeHttp(Func<HttpRequestMessage, Task<HttpResponseMessage>> answer) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => answer(request);
}
