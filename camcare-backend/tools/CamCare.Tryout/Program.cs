// CamCare try-out: plays every role against your running backend, one step at a time.
//   dotnet run --project tools/CamCare.Tryout
// Options: --api <url> (default http://localhost:8080), --totp-secret <base32> (skip typing authenticator codes),
//          --provider-phone <number>, --customer-phone <number>, --otp-url <url> (test harness only).
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CamCare.Application.Auth;

var options = Options.Parse(args);
var ui = new Console2();
var repoRoot = RepoRoot.Find();
var env = DotEnv.Read(repoRoot is null ? null : Path.Combine(repoRoot, ".env"));
using var http = new HttpClient { BaseAddress = new Uri(options.Api.TrimEnd('/') + "/"), Timeout = TimeSpan.FromSeconds(30) };
var api = new Api(http, ui);
var codes = new OtpCodes(options, repoRoot, ui);

try
{
    ui.Title("CamCare try-out");
    ui.Line($"Backend: {options.Api}");

    // ---------- 1. The backend is up ----------
    ui.Step("1. Checking the backend is running");
    var health = await api.Raw(HttpMethod.Get, "health/ready", null, null);
    if (health.Status != HttpStatusCode.OK)
    {
        ui.Fail($"The backend answered {(int)health.Status}. Is 'docker compose up' running? Check its window for a red error.");
        return 1;
    }

    ui.Ok("The API and the database are healthy.");

    // ---------- 2. Admin with a second factor ----------
    ui.Step("2. Signing in as the admin");
    var adminEmail = options.AdminEmail ?? env.GetValueOrDefault("SEED_ADMIN_EMAIL");
    var adminPassword = options.AdminPassword ?? env.GetValueOrDefault("SEED_ADMIN_PASSWORD");
    if (string.IsNullOrWhiteSpace(adminEmail) || string.IsNullOrWhiteSpace(adminPassword))
    {
        ui.Fail("Set SEED_ADMIN_EMAIL and SEED_ADMIN_PASSWORD in .env, then restart with 'docker compose up' so the admin is created.");
        return 1;
    }

    var admin = await AdminSession.SignInAsync(api, ui, adminEmail, adminPassword, options.TotpSecret);
    if (admin is null)
    {
        return 1;
    }

    // ---------- 3. Categories ----------
    ui.Step("3. Reading the categories (anyone can)");
    var categories = (await api.Get("api/v1/categories", null)).AsArray();
    foreach (var c in categories)
    {
        ui.Line($"   - {c!["name"]}");
    }

    var cleaningId = FindCategory(categories, "Home cleaning");
    var acId = FindCategory(categories, "AC repair and service");

    // ---------- 4. A provider signs up and applies ----------
    ui.Step("4. A provider signs up with a phone number");
    var provider = await PhoneSession.SignInAsync(api, codes, ui, options.ProviderPhone, "Sokha Home Services");
    var me = await api.Get("api/v1/me", provider.Token);
    var roles = me["roles"]!.AsArray().Select(r => r!.GetValue<string>()).ToList();
    var providerId = me["id"]!.GetValue<string>();
    if (!roles.Contains("provider"))
    {
        ui.Line("   Submitting a provider application (ID card and certificate, both test files).");
        await api.Send(HttpMethod.Post, "api/v1/provider/application", provider.Token, new
        {
            businessName = "Sokha Home Services",
            type = "individual",
            bio = "Cleaning and air-conditioning in Phnom Penh.",
            documents = new[]
            {
                new { docType = "national_id", fileKey = "tryout/national-id.jpg" },
                new { docType = "certificate_or_reference", fileKey = "tryout/certificate.pdf" },
            },
            categoryIds = new[] { cleaningId, acId },
        });
        await provider.RefreshAsync(api); // the new provider role arrives with a fresh token
        ui.Ok("Application submitted. Status: pending until an admin approves it.");
    }
    else
    {
        ui.Ok("This phone number is already a provider (from an earlier run).");
    }

    // ---------- 5. Admin approves ----------
    ui.Step("5. The admin approves the provider");
    var pending = (await api.Get("api/v1/admin/provider-applications", admin)).AsArray();
    if (pending.Any(p => p!["providerId"]!.GetValue<string>() == providerId))
    {
        await api.Send(HttpMethod.Post, $"api/v1/admin/provider-applications/{providerId}/decision", admin, new { approve = true, reason = "Documents checked (try-out)." });
        ui.Ok("Approved. The provider is now verified.");
    }
    else
    {
        ui.Ok("Nothing pending: the provider was approved in an earlier run.");
    }

    // ---------- 6. Provider sets up services and schedule ----------
    ui.Step("6. The provider lists services and sets working hours");
    var mine = (await api.Get("api/v1/provider/services", provider.Token)).AsArray();
    var cleanService = mine.FirstOrDefault(s => s!["titleEn"]!.GetValue<string>() == "Standard home clean")?["id"]?.GetValue<string>();
    var acService = mine.FirstOrDefault(s => s!["titleEn"]!.GetValue<string>() == "AC check and quote")?["id"]?.GetValue<string>();
    cleanService ??= (await api.Send(HttpMethod.Post, "api/v1/provider/services", provider.Token, new
    {
        categoryId = cleaningId, titleEn = "Standard home clean", description = "Two rooms, kitchen and bathroom.",
        bookingType = "fixed_price", basePrice = 25, currency = "USD", durationMinutes = 120,
    }))["id"]!.GetValue<string>();
    acService ??= (await api.Send(HttpMethod.Post, "api/v1/provider/services", provider.Token, new
    {
        categoryId = acId, titleEn = "AC check and quote", description = "Inspection, then a written quotation.",
        bookingType = "quote_based", currency = "USD", durationMinutes = 60,
    }))["id"]!.GetValue<string>();
    ui.Ok("Services: 'Standard home clean' ($25, fixed price, 2 hours) and 'AC check and quote' (priced by quotation).");

    var days = new[] { "monday", "tuesday", "wednesday", "thursday", "friday", "saturday" };
    await api.Send(HttpMethod.Put, "api/v1/provider/schedule/hours", provider.Token,
        new { blocks = days.Select(d => new { weekday = d, start = "08:00:00", end = "17:00:00" }) });
    await api.Send(HttpMethod.Put, "api/v1/provider/schedule/districts", provider.Token, new { districts = new[] { "Daun Penh", "Chamkar Mon", "Toul Kork" } });
    ui.Ok("Hours: Monday to Saturday, 08:00 to 17:00. Districts: Daun Penh, Chamkar Mon, Toul Kork.");

    // ---------- 7. Customer finds the provider ----------
    ui.Step("7. A customer signs up and searches");
    var customer = await PhoneSession.SignInAsync(api, codes, ui, options.CustomerPhone, "Dara");
    var found = await api.Get($"api/v1/providers?categoryId={cleaningId}&district=Daun%20Penh", null);
    ui.Ok($"Search for home cleaning in Daun Penh found {found["total"]} provider(s).");
    var profile = await api.Get($"api/v1/providers/{providerId}", null);
    ui.Line($"   Profile: {profile["businessName"]}, {profile["services"]!.AsArray().Count} services, districts: {string.Join(", ", profile["districts"]!.AsArray().Select(d => d!.GetValue<string>()))}");

    // ---------- 8. Customer books a free time ----------
    ui.Step("8. The customer picks a free time and books the cleaning");
    var (date, slot) = await FirstFreeSlotAsync(api, cleanService);
    if (slot is null)
    {
        ui.Fail("No free time in the next 14 days. Run the try-out again later, or reset the database.");
        return 1;
    }

    var startLocal = DateTimeOffset.Parse(slot["start"]!.GetValue<string>(), CultureInfo.InvariantCulture).ToOffset(TimeSpan.FromHours(7));
    ui.Line($"   First free time: {date:dddd d MMMM} at {startLocal:HH:mm} (Phnom Penh time).");
    var booking = await api.Send(HttpMethod.Post, "api/v1/bookings", customer.Token, new
    {
        serviceId = cleanService, addressLine = "No. 12, Street 178", addressDistrict = "Daun Penh",
        problemDescription = "Please bring your own cleaning products.",
        preferredStart = slot["start"]!.GetValue<string>(), preferredEnd = slot["end"]!.GetValue<string>(),
    });
    var bookingId = booking["id"]!.GetValue<string>();
    ui.Ok($"Booking {booking["code"]} requested.");

    // ---------- 9. Provider accepts ----------
    ui.Step("9. The provider sees the request and accepts it");
    var seen = await api.Get($"api/v1/bookings/{bookingId}", provider.Token);
    ui.Line($"   Before accepting the provider sees the district ({seen["addressDistrict"]}) but not the street: {(seen["addressLine"] is null ? "hidden" : "visible")}.");
    var accepted = await api.Send(HttpMethod.Post, $"api/v1/bookings/{bookingId}/accept", provider.Token, null);
    ui.Ok($"Accepted. Status: {accepted["status"]}. Total ${Usd(accepted["total"])}, platform commission ${Usd(accepted["commissionAmount"])}, provider earns ${Usd(accepted["providerEarnings"])}.");
    ui.Line("   The time is now held for 15 minutes while the customer pays. The customer pays in step 11.");

    // ---------- 10. Quote-based job ----------
    ui.Step("10. A quote-based job: request, inspection, quotation, revision, acceptance");
    var acBooking = await api.Send(HttpMethod.Post, "api/v1/bookings", customer.Token, new
    {
        serviceId = acService, addressLine = "No. 12, Street 178", addressDistrict = "Daun Penh",
        problemDescription = "The bedroom air conditioner leaks water.",
    });
    var acId2 = acBooking["id"]!.GetValue<string>();
    await api.Send(HttpMethod.Post, $"api/v1/bookings/{acId2}/accept", provider.Token, null);
    // Times come from the provider's real availability, so running the try-out again never asks for a slot an
    // earlier run already booked.
    var inspectStart = await FreeWindowAsync(api, cleanService, DateOnly.FromDateTime(startLocal.Date.AddDays(1)), TimeSpan.FromMinutes(30))
        ?? throw new ApiException("The provider has no free time for an inspection in the next 3 weeks. Reset test data with 'docker compose down -v'.");

    await api.Send(HttpMethod.Post, $"api/v1/bookings/{acId2}/inspection", provider.Token, new { start = inspectStart, end = inspectStart.AddMinutes(30) });
    ui.Ok($"Inspection set for {inspectStart:dddd d MMMM} at {inspectStart:HH:mm}.");

    // The job itself: the first free 2 hours from the day after the inspection.
    var jobStart = await FreeWindowAsync(api, cleanService, DateOnly.FromDateTime(inspectStart.Date.AddDays(1)), TimeSpan.FromHours(2))
        ?? throw new ApiException("The provider has no free 2 hours in the next 3 weeks. Reset test data with 'docker compose down -v'.");
    var lines = new object[]
    {
        new { kind = "labor", description = "Labor (1.5 hours)", quantity = 1.5, unitPrice = 30 },
        new { kind = "material", description = "Drain pipe", quantity = 1, unitPrice = 30 },
        new { kind = "inspection", description = "Inspection fee", quantity = 1, unitPrice = 10 },
    };
    var q1 = await api.Send(HttpMethod.Post, $"api/v1/bookings/{acId2}/quotation", provider.Token, new
    {
        lines, validUntil = DateTimeOffset.UtcNow.AddDays(5), note = "Drain pipe is cracked.", proposedStart = jobStart, proposedEnd = jobStart.AddHours(2),
    });
    var v1 = q1["versions"]!.AsArray().Last()!;
    ui.Ok($"Quotation version {v1["versionNo"]}: ${Usd(v1["total"])}.");
    await api.Send(HttpMethod.Post, $"api/v1/bookings/{acId2}/quotation/{v1["id"]}/decision", customer.Token, new { decision = "request_revision" });
    ui.Line("   The customer asks for a lower price.");
    var q2 = await api.Send(HttpMethod.Post, $"api/v1/bookings/{acId2}/quotation", provider.Token, new
    {
        lines = lines.Take(2).ToArray(), validUntil = DateTimeOffset.UtcNow.AddDays(5), note = "Inspection fee waived.", proposedStart = jobStart, proposedEnd = jobStart.AddHours(2),
    });
    var v2 = q2["versions"]!.AsArray().Last()!;
    ui.Ok($"Quotation version {v2["versionNo"]}: ${Usd(v2["total"])}.");
    var agreed = await api.Send(HttpMethod.Post, $"api/v1/bookings/{acId2}/quotation/{v2["id"]}/decision", customer.Token, new { decision = "accept" });
    ui.Ok($"The customer accepts. Status: {agreed["status"]}, total ${Usd(agreed["total"])}, job on {jobStart:dddd d MMMM} at {jobStart:HH:mm}.");
    var acChat = await api.Send(HttpMethod.Post, $"api/v1/bookings/{acId2}/conversation", customer.Token, null);
    var acMessages = (await api.Get($"api/v1/conversations/{acChat["id"]}/messages?limit=20", customer.Token)).AsArray().Reverse().ToList();
    ui.Ok("The booking chat shows each step:");
    foreach (var m in acMessages)
    {
        var card = m!["quotation"];
        ui.Line(card is null
            ? $"      [{m["kind"]}] {m["body"]}"
            : $"      [{m["kind"]}] {m["body"]}  (now: {card["status"]})");
    }

    // ---------- 11. Paying with KHQR ----------
    ui.Step("11. The customer pays both bookings with KHQR");
    foreach (var (id, label) in new[] { (bookingId, "cleaning"), (acId2, "AC job") })
    {
        var pay = await api.Send(HttpMethod.Post, $"api/v1/bookings/{id}/payments/khqr", customer.Token, null);
        var qr = pay["qr"]!.GetValue<string>();
        ui.Ok($"KHQR code for the {label} ({pay["bookingCode"]}): ${Usd(pay["amount"])}, valid until {pay["expiresAt"]!.GetValue<DateTimeOffset>().ToOffset(TimeSpan.FromHours(7)):HH:mm}.");
        ui.Line($"      {(qr.Length > 60 ? qr[..60] + "..." : qr)}");

        // A real customer scans the code in a banking app. In development the API can pretend the transfer arrived.
        var simulated = await api.Raw(HttpMethod.Post, $"api/v1/dev/payments/{pay["id"]}/simulate-paid", customer.Token, null);
        if (simulated.Status != HttpStatusCode.NoContent)
        {
            ui.Line("      The backend is not simulating payments (a real Bakong gateway is set), so this step stops here.");
            break;
        }

        var done = await api.Get($"api/v1/payments/{pay["id"]}", customer.Token);
        ui.Ok($"Transfer received (simulated). Payment: {done["status"]}, booking: {done["bookingStatus"]}.");
    }

    // ---------- 12. Chat ----------
    ui.Step("12. Customer and provider chat about the cleaning");
    var chat = await api.Send(HttpMethod.Post, $"api/v1/bookings/{bookingId}/conversation", customer.Token, null);
    var chatId = chat["id"]!.GetValue<string>();
    await api.Send(HttpMethod.Post, $"api/v1/conversations/{chatId}/messages", customer.Token, new { body = "Hello! Please bring a ladder for the ceiling fan." });
    ui.Ok("The customer sends: \"Hello! Please bring a ladder for the ceiling fan.\"");
    var inbox = await api.Get("api/v1/conversations", provider.Token);
    var row = inbox["items"]!.AsArray().First(r => r!["id"]!.GetValue<string>() == chatId)!;
    ui.Ok($"The provider's chat list: {row["otherPartyName"]} about {row["bookingCode"]}, {row["unread"]} unread.");
    await api.Send(HttpMethod.Post, $"api/v1/conversations/{chatId}/read", provider.Token, null);
    await api.Send(HttpMethod.Post, $"api/v1/conversations/{chatId}/messages", provider.Token, new { body = "No problem, I will bring one." });
    var thread = await api.Get($"api/v1/conversations/{chatId}/messages?limit=10", customer.Token);
    var first = thread.AsArray().Last()!;
    ui.Ok($"The provider read it and replied. The chat now has {thread.AsArray().Count} messages; the customer's first one is {(first["readAt"] is null ? "unread" : "marked read")}.");
    ui.Line("   Open apps get new messages instantly over SignalR at /hubs/chat.");

    // A small photo with a GPS location in it, like a phone would send.
    using (var form = new MultipartFormDataContent())
    {
        var photoContent = new ByteArrayContent(TestPhoto.WithGps());
        photoContent.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(photoContent, "photo", "fan.jpg");
        form.Add(new StringContent("This is the fan."), "caption");
        using var upload = new HttpRequestMessage(HttpMethod.Post, $"api/v1/conversations/{chatId}/photos") { Content = form };
        upload.Headers.Authorization = new AuthenticationHeaderValue("Bearer", customer.Token);
        using var sent = await http.SendAsync(upload);
        var sentBody = JsonNode.Parse(await sent.Content.ReadAsStringAsync());
        if (!sent.IsSuccessStatusCode)
        {
            throw new ApiException($"POST /api/v1/conversations/{chatId}/photos answered {(int)sent.StatusCode}: {sentBody?["detail"] ?? sentBody?["title"]}");
        }

        var link = sentBody!["photoUrl"]!.GetValue<string>();
        var stored = await http.GetByteArrayAsync(new Uri(link));
        var where = link.Contains("r2.cloudflarestorage.com", StringComparison.Ordinal) ? "Cloudflare R2" : "the local folder (no R2 set)";
        var clean = stored.AsSpan().IndexOf("GPS"u8) < 0;
        ui.Ok($"The customer sends a photo. Stored in {where}; its private link works; GPS location {(clean ? "removed" : "STILL PRESENT")}.");
        if (!clean)
        {
            throw new ApiException("The stored photo still contains its GPS data.");
        }
    }

    // ---------- Done ----------
    ui.Title("Everything works end to end");
    ui.Line("Accounts on your local backend:");
    ui.Line($"   Admin     {adminEmail}  (password from .env, code from your authenticator app)");
    ui.Line($"   Provider  {options.ProviderPhone}  (one-time code in the 'docker compose' window)");
    ui.Line($"   Customer  {options.CustomerPhone}");
    ui.Line("Both bookings are paid. The next steps of a job (start, finish, confirm) come with the provider app. Run this again any time: it reuses the same accounts.");
    return 0;
}
catch (ApiException ex)
{
    ui.Fail(ex.Message);
    ui.Line("Copy everything above this line and send it to me, with the last lines of the 'docker compose' window.");
    return 1;
}
catch (HttpRequestException ex)
{
    ui.Fail($"Could not reach {options.Api}: {ex.Message}. Is 'docker compose up' running?");
    return 1;
}

static string Usd(JsonNode? amount) =>
    amount is null ? "-" : amount.GetValue<decimal>().ToString("0.00", CultureInfo.InvariantCulture);

static string FindCategory(JsonArray categories, string name) =>
    categories.FirstOrDefault(c => string.Equals(c!["name"]!.GetValue<string>(), name, StringComparison.OrdinalIgnoreCase))?["id"]!.GetValue<string>()
    ?? throw new ApiException($"The category '{name}' is missing. The database seed did not load: reset it with 'docker compose down -v' and start again.");

static async Task<(DateOnly Date, JsonNode? Slot)> FirstFreeSlotAsync(Api api, string serviceId)
{
    var today = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).DateTime);
    for (var d = 1; d <= 14; d++)
    {
        var date = today.AddDays(d);
        var slots = (await api.Get($"api/v1/services/{serviceId}/availability?date={date:yyyy-MM-dd}", null)).AsArray();
        if (slots.Count > 0)
        {
            return (date, slots[0]);
        }
    }

    return (today, null);
}

// The first time from a date on when the provider is free for the whole length (free slots that follow each other).
static async Task<DateTimeOffset?> FreeWindowAsync(Api api, string serviceId, DateOnly from, TimeSpan length)
{
    for (var d = 0; d < 21; d++)
    {
        var date = from.AddDays(d);
        var slots = (await api.Get($"api/v1/services/{serviceId}/availability?date={date:yyyy-MM-dd}", null)).AsArray()
            .Select(x => (Start: DateTimeOffset.Parse(x!["start"]!.GetValue<string>(), CultureInfo.InvariantCulture),
                          End: DateTimeOffset.Parse(x!["end"]!.GetValue<string>(), CultureInfo.InvariantCulture)))
            .OrderBy(x => x.Start)
            .ToList();
        for (var i = 0; i < slots.Count; i++)
        {
            var end = slots[i].End;
            for (var j = i + 1; j < slots.Count && end - slots[i].Start < length && slots[j].Start <= end; j++)
            {
                end = slots[j].End > end ? slots[j].End : end;
            }

            if (end - slots[i].Start >= length)
            {
                return slots[i].Start.ToOffset(TimeSpan.FromHours(7));
            }
        }
    }

    return null;
}

internal sealed record Options(string Api, string? TotpSecret, string ProviderPhone, string CustomerPhone, string? OtpUrl, string? AdminEmail, string? AdminPassword)
{
    public static Options Parse(string[] args)
    {
        string? Get(string name)
        {
            var i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        return new Options(
            Get("--api") ?? "http://localhost:8080",
            Get("--totp-secret"),
            Get("--provider-phone") ?? "+85512000101",
            Get("--customer-phone") ?? "+85512000202",
            Get("--otp-url"),
            Get("--admin-email"),
            Get("--admin-password"));
    }
}

internal sealed class ApiException(string message) : Exception(message);

internal sealed record RawResponse(HttpStatusCode Status, JsonNode? Body);

/// <summary>Small JSON client. Any answer other than 2xx stops the run with the API's own error code and message.</summary>
internal sealed class Api(HttpClient http, Console2 ui)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<RawResponse> Raw(HttpMethod method, string path, string? token, object? body)
    {
        for (var attempt = 0; ; attempt++)
        {
            using var request = new HttpRequestMessage(method, path);
            if (token is not null)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            if (body is not null)
            {
                request.Content = JsonContent.Create(body, options: Json);
            }

            using var response = await http.SendAsync(request);
            var text = await response.Content.ReadAsStringAsync();
            if (response.StatusCode == HttpStatusCode.TooManyRequests && attempt < 2)
            {
                ui.Line("   (sign-in limit reached: waiting a minute, then retrying)");
                await Task.Delay(TimeSpan.FromSeconds(61));
                continue;
            }

            JsonNode? parsed = null;
            if (!string.IsNullOrWhiteSpace(text))
            {
                try { parsed = JsonNode.Parse(text); } catch (JsonException) { parsed = JsonValue.Create(text); }
            }

            return new RawResponse(response.StatusCode, parsed);
        }
    }

    public async Task<JsonNode> Get(string path, string? token) => Ensure(await Raw(HttpMethod.Get, path, token, null), "GET", path);

    public async Task<JsonNode> Send(HttpMethod method, string path, string? token, object? body) =>
        Ensure(await Raw(method, path, token, body), method.Method, path);

    private static JsonNode Ensure(RawResponse response, string method, string path)
    {
        if ((int)response.Status is >= 200 and < 300)
        {
            return response.Body ?? new JsonObject();
        }

        var code = response.Body?["code"]?.ToString();
        var detail = response.Body?["detail"]?.ToString() ?? response.Body?["title"]?.ToString() ?? response.Body?.ToJsonString();
        throw new ApiException($"{method} /{path} answered {(int)response.Status}{(code is null ? "" : $" ({code})")}: {detail}");
    }
}

internal static class AdminSession
{
    public static async Task<string?> SignInAsync(Api api, Console2 ui, string email, string password, string? knownSecret)
    {
        var first = await api.Raw(HttpMethod.Post, "api/v1/auth/login", null, new { email, password });
        var code = first.Body?["code"]?.ToString();
        if (first.Status == HttpStatusCode.OK)
        {
            // First run: the admin has no authenticator yet. Set one up now.
            ui.Ok("Password accepted. This admin has no second factor yet, so let's set one up.");
            var token = first.Body!["accessToken"]!.GetValue<string>();
            var enrolment = await api.Send(HttpMethod.Post, "api/v1/admin/mfa/enroll", token, null);
            var secret = enrolment["secretBase32"]!.GetValue<string>();
            ui.Line("");
            ui.Line("   Open an authenticator app on your phone (Google Authenticator, Microsoft Authenticator, 1Password...).");
            ui.Line("   Add an account, choose 'Enter a setup key', and type:");
            ui.Line($"      Account: CamCare admin");
            ui.Line($"      Key:     {secret}");
            ui.Line("      Type:    Time based");
            ui.Line("   Keep this key private. You need the app every time the admin signs in.");
            ui.Line("");
            var confirmCode = AskCode(ui, secret, "Type the 6-digit code your app shows now");
            await api.Send(HttpMethod.Post, "api/v1/admin/mfa/confirm", token, new { code = confirmCode });
            ui.Ok("Authenticator confirmed. Admin actions now need password + code.");
            knownSecret = secret;
            await WaitForNextCodeAsync(ui, knownSecret is not null);
        }
        else if (code != "auth.mfa_required")
        {
            ui.Fail($"Admin sign-in refused ({code}). Check SEED_ADMIN_EMAIL and SEED_ADMIN_PASSWORD in .env match what the API started with.");
            return null;
        }

        for (var attempt = 1; attempt <= 3; attempt++)
        {
            var totp = AskCode(ui, knownSecret, attempt == 1 ? "Type the current 6-digit code from your authenticator app" : "That code did not work. Wait for a new code and type it");
            var signIn = await api.Raw(HttpMethod.Post, "api/v1/auth/login", null, new { email, password, totpCode = totp });
            if (signIn.Status == HttpStatusCode.OK)
            {
                ui.Ok("Signed in as admin with password + authenticator code.");
                return signIn.Body!["accessToken"]!.GetValue<string>();
            }

            if (knownSecret is not null)
            {
                await WaitForNextCodeAsync(ui, true);
            }
        }

        ui.Fail("Three codes were refused. Check the phone's clock is set automatically, then run the try-out again.");
        return null;
    }

    private static string AskCode(Console2 ui, string? secret, string prompt)
    {
        if (secret is not null)
        {
            var computed = Totp.Generate(Base32.Decode(secret), Totp.StepOf(DateTimeOffset.UtcNow));
            if (Console.IsInputRedirected)
            {
                return computed;
            }

            var typed = ui.Ask($"   {prompt} (or press Enter and I'll work it out from the key)");
            return string.IsNullOrWhiteSpace(typed) ? computed : typed.Trim();
        }

        return ui.Ask($"   {prompt}").Trim();
    }

    // A code can be used once. After confirming, the sign-in needs the next code, so wait for the 30-second window to roll.
    private static async Task WaitForNextCodeAsync(Console2 ui, bool automatic)
    {
        var wait = Totp.StepSeconds - (int)(DateTimeOffset.UtcNow.ToUnixTimeSeconds() % Totp.StepSeconds) + 1;
        ui.Line(automatic
            ? $"   Waiting {wait} seconds for the next code (each code works only once)..."
            : "   Each code works once: wait for your app to show a new code.");
        if (automatic)
        {
            await Task.Delay(TimeSpan.FromSeconds(wait));
        }
    }
}

internal sealed class PhoneSession
{
    private string _refresh = string.Empty;

    public string Token { get; private set; } = string.Empty;

    public static async Task<PhoneSession> SignInAsync(Api api, OtpCodes codes, Console2 ui, string phone, string name)
    {
        var request = await api.Raw(HttpMethod.Post, "api/v1/auth/otp/request", null, new { phone });
        var reason = request.Body?["code"]?.ToString();
        if (request.Status != HttpStatusCode.Accepted && reason != "otp.too_soon")
        {
            throw new ApiException($"Asking for a code for {phone} answered {(int)request.Status} ({reason}).");
        }

        var code = await codes.LatestAsync(phone);
        var signIn = await api.Send(HttpMethod.Post, "api/v1/auth/otp/verify", null, new { phone, code, displayName = name });
        var session = new PhoneSession { Token = signIn["accessToken"]!.GetValue<string>(), _refresh = signIn["refreshToken"]!.GetValue<string>() };
        var isNew = signIn["isNewUser"]?.GetValue<bool>() == true;
        ui.Ok($"{name} ({phone}) {(isNew ? "signed up" : "signed in")} with the code {code} from the log.");
        return session;
    }

    public async Task RefreshAsync(Api api)
    {
        var next = await api.Send(HttpMethod.Post, "api/v1/auth/refresh", null, new { refreshToken = _refresh });
        Token = next["accessToken"]!.GetValue<string>();
        _refresh = next["refreshToken"]!.GetValue<string>();
    }
}

/// <summary>In Development the API writes each one-time code to its log instead of sending an SMS. This reads it back.</summary>
internal sealed partial class OtpCodes(Options options, string? repoRoot, Console2 ui)
{
    public async Task<string> LatestAsync(string phone)
    {
        var digits = new string(phone.Where(char.IsAsciiDigit).ToArray());
        var national = digits.StartsWith("855", StringComparison.Ordinal) ? digits[3..] : digits.TrimStart('0');
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var code = options.OtpUrl is not null ? await FromUrlAsync(national) : FromDockerLog(national);
            if (code is not null)
            {
                return code;
            }

            await Task.Delay(TimeSpan.FromSeconds(1));
        }

        throw new ApiException($"No one-time code for {phone} in the API log. Is the API running in Development (it is, with the docker-compose.yml here)?");
    }

    private async Task<string?> FromUrlAsync(string national)
    {
        using var http = new HttpClient();
        var text = await http.GetStringAsync($"{options.OtpUrl!.TrimEnd('/')}/+855{national}");
        return JsonNode.Parse(text)?["code"]?.GetValue<string>();
    }

    private string? FromDockerLog(string national)
    {
        var start = new ProcessStartInfo("docker", "compose logs api --since 10m --no-color")
        {
            WorkingDirectory = repoRoot ?? Environment.CurrentDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        try
        {
            using var process = Process.Start(start)!;
            var log = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            // The JSON log may write "+" as +.
            return CodeLine().Matches(log).Where(m => m.Groups[1].Value == national).Select(m => m.Groups[2].Value).LastOrDefault();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            ui.Fail("The 'docker' command was not found. Install Docker Desktop and open it first.");
            throw new ApiException("Docker is not available.");
        }
    }

    [GeneratedRegex(@"one-time code for (?:\+|\\u002B)855(\d+) is (\d{6})")]
    private static partial Regex CodeLine();
}

internal static class RepoRoot
{
    public static string? Find()
    {
        for (var dir = new DirectoryInfo(Environment.CurrentDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "docker-compose.yml")))
            {
                return dir.FullName;
            }
        }

        return null;
    }
}

internal static class DotEnv
{
    public static Dictionary<string, string> Read(string? path)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        if (path is null || !File.Exists(path))
        {
            return values;
        }

        foreach (var line in File.ReadAllLines(path))
        {
            var trimmed = line.Trim();
            var eq = trimmed.IndexOf('=', StringComparison.Ordinal);
            if (trimmed.Length == 0 || trimmed.StartsWith('#') || eq <= 0)
            {
                continue;
            }

            values[trimmed[..eq].Trim()] = trimmed[(eq + 1)..].Trim().Trim('"');
        }

        return values;
    }
}

internal sealed class Console2
{
    public void Title(string text)
    {
        Console.WriteLine();
        Console.WriteLine(text);
        Console.WriteLine(new string('=', text.Length));
    }

    public void Step(string text)
    {
        Console.WriteLine();
        Console.WriteLine(text);
    }

    public void Line(string text) => Console.WriteLine(text);

    public void Ok(string text) => Console.WriteLine($"   OK  {text}");

    public void Fail(string text) => Console.WriteLine($"   X   {text}");

    public string Ask(string prompt)
    {
        Console.Write($"{prompt}: ");
        return Console.ReadLine() ?? string.Empty;
    }
}


/// <summary>A tiny JPEG with an EXIF block that holds a GPS note, to check the server removes it.</summary>
internal static class TestPhoto
{
    public static byte[] WithGps()
    {
        static byte[] Segment(byte marker, byte[] payload) =>
            [0xFF, marker, (byte)((payload.Length + 2) >> 8), (byte)(payload.Length + 2), .. payload];
        byte[] tiff = [.. "II*\0"u8, 0x08, 0, 0, 0, 0x01, 0, 0x12, 0x01, 0x03, 0, 0x01, 0, 0, 0, 0x01, 0, 0, 0, 0, 0, 0, 0, .. "GPS 11.5564N 104.9282E"u8];
        return
        [
            0xFF, 0xD8,
            .. Segment(0xE0, [.. "JFIF\0"u8, 1, 1, 0, 0, 1, 0, 1, 0, 0]),
            .. Segment(0xE1, [.. "Exif\0\0"u8, .. tiff]),
            .. Segment(0xDB, [0x00, .. Enumerable.Repeat((byte)1, 64)]),
            .. Segment(0xC0, [0x08, 0x00, 0x01, 0x00, 0x01, 0x01, 0x01, 0x11, 0x00]),
            .. Segment(0xDA, [0x01, 0x01, 0x00, 0x00, 0x3F, 0x00]),
            0x12, 0x34, 0x56, 0x78, 0xFF, 0xD9,
        ];
    }
}
