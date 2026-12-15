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
    }

    private static bool Unavailable(Func<object> action)
    {
        try { action(); return false; }
        catch (GatewayUnavailableException) { return true; }
    }
}

internal sealed class FakeHttp(Func<HttpRequestMessage, Task<HttpResponseMessage>> answer) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => answer(request);
}
