using System.Text;
using CamCare.Application.Abstractions;
using CamCare.Application.Features.Accounts;
using CamCare.Application.Features.Admin;
using CamCare.Application.Features.Legal;
using CamCare.Application.Features.Marketplace;
using CamCare.Application.Features.MoneySafety;
using CamCare.Application.Features.Trust;
using CamCare.Domain;
using CamCare.Domain.Auth;
using CamCare.Domain.Bookings;
using CamCare.Domain.Common;
using CamCare.Domain.Providers;
using CamCare.Domain.Scheduling;
using CamCare.Infrastructure.Security;

/// <summary>Step 3: deleting an account, the settings page, the CSV exports, the Help contacts and the policy pages.</summary>
internal static class AccountChecks
{
    private static readonly string[] Pages = ["privacy", "terms"];
    private static readonly decimal[] BadRates = [51m, -1m, 10.125m];

    public static void Run(Action<string, Func<bool>> check, DateTimeOffset start)
    {
        var ct = CancellationToken.None;

        // ---------- CSV ----------
        check("csv: commas, quotes and line breaks are quoted",
            () => Csv.Cell("Sokha, Cool Air") == "\"Sokha, Cool Air\"" && Csv.Cell("He said \"hi\"") == "\"He said \"\"hi\"\"\"" && Csv.Cell("a\nb") == "\"a\nb\"");
        check("csv: a value that starts like a formula cannot run in a spreadsheet",
            () => Csv.Cell("=HYPERLINK(\"x\")") == "\"'=HYPERLINK(\"\"x\"\")\"" && Csv.Cell("+855 12") == "'+855 12" && Csv.Cell("@me") == "'@me");
        check("csv: plain numbers and empty cells stay as they are", () => Csv.Cell("12.50") == "12.50" && Csv.Cell("-5.00") == "-5.00" && Csv.Cell(null) == string.Empty);
        var bytes = new Csv("Provider", "Amount").ToBytes();
        check("csv: starts with a byte order mark so Excel reads Khmer, and ends rows with CRLF",
            () => bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF && Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3) == "Provider,Amount\r\n");

        // ---------- Help contacts ----------
        var support = SupportSettings.From(" @CamCareSupport ", " Help@CamCare.com ", " Every day, 8:00 to 20:00 ");
        var view = SupportInfo.View(support);
        check("support: the Telegram name loses its @, the email is lower case, and a t.me link is made",
            () => view.Available && view.Telegram == "CamCareSupport" && view.TelegramUrl == "https://t.me/CamCareSupport" && view.Email == "help@camcare.com"
                  && view.Hours == "Every day, 8:00 to 20:00");
        check("support: nothing set means not available (the apps show no broken links)", () => !SupportInfo.View(SupportSettings.None).Available);
        check("support: a phone number or a link instead of a Telegram name is refused at start-up",
            () => Throws(() => SupportSettings.From("+85512345678", null, null)) && Throws(() => SupportSettings.From("https://t.me/x", null, null))
                  && Throws(() => SupportSettings.From(null, "not-an-email", null)));

        // ---------- Policy pages ----------
        check("legal: privacy and terms exist in English and Khmer with the same sections",
            () => Pages.All(k => LegalDocuments.Find(k, "en") is { } en && LegalDocuments.Find(k, "km") is { } km
                  && en.Sections.Count == km.Sections.Count && en.Sections.Count >= 10 && km.Title != en.Title));
        check("legal: an unknown page is not found, and an unknown language falls back to English",
            () => LegalDocuments.Find("cookies", "en") is null && LegalDocuments.Find("terms", "fr")!.Language == "en");
        check("legal: the terms state the cancellation rules the app applies (3 hours, 20%)",
            () => LegalDocuments.Find("terms", "en")!.Sections.Any(s => s.Body.Contains("3 hours", StringComparison.Ordinal) && s.Body.Contains("20%", StringComparison.Ordinal)));

        // ---------- Deleting an account ----------
        var clock = new MarketClock(start);
        var m = new MemMarket();
        var users = new MemUsers();
        var payments = new MemPayments(m);
        var money = new MemMoneyStore(m, payments, users);
        var reviews = new MemReviewStore(m);
        var trust = new MemTrustStore(m, users, reviews);
        var files = new MemStorage();
        var store = new MemAccountDeletionStore(m, users, money, trust);
        var hasher = new Pbkdf2PasswordHasher();
        var earned = new List<EarningLine>();
        var earnings = new FixedEarnings(earned);

        var customer = User.RegisterCustomer("srey@example.com", hasher.Hash("Correct-horse-9"), "Srey Pov Chan", Phone("+85512700001"), "en", start);
        var provider = User.RegisterCustomer("dara@example.com", hasher.Hash("Dara-password-1"), "Dara", Phone("+85512700002"), "en", start);
        provider.AddRole(UserRole.Provider);
        var phoneOnly = User.RegisterWithPhone(Phone("+85512700003"), "Kosal", start);
        var admin = User.RegisterAdmin("admin@camcare.local", hasher.Hash("Admin-password-1"), "Admin", start);
        users.All.AddRange([customer, provider, phoneOnly, admin]);
        m.AddProvider(provider.Id, "Dara Cool Air", verified: true, admin.Id, start, Guid.NewGuid());
        trust.Photos.Add(new ProviderPhoto(Guid.NewGuid(), provider.Id, PhotoKind.Profile, "provider-photos/p/1.jpg", "image/jpeg", 10, null, start));
        files.Files["provider-photos/p/1.jpg"] = ([1], "image/jpeg");

        AccountDeletionHandler Deletion(User who) =>
            new(new TestUser(who.Id, [Roles.Customer]), users, hasher, store, money, earnings, files, m, m, clock);

        var booking = Booking.Request(customer.Id, provider.Id, Guid.NewGuid(), BookingType.FixedPrice, "USD", "House 12, Street 51", "Toul Kork", null, null,
            new TimeRange(start.AddDays(1), start.AddDays(1).AddHours(1)), start);
        m.Bookings.Add(booking);

        var blocked = Deletion(customer).CheckAsync(ct).Result;
        check("delete: an open booking blocks deletion, naming the booking",
            () => blocked.IsSuccess && !blocked.Value!.CanDelete && blocked.Value.NeedsPassword
                  && blocked.Value.Blockers.Single().Code == "open_bookings" && blocked.Value.Blockers[0].BookingCodes.Count == 1);
        check("delete: trying anyway is refused with the reason",
            () => Deletion(customer).DeleteAsync(new DeleteAccountRequest("Correct-horse-9", true), ct).Result.Failure?.Code == "account.open_bookings");

        booking.Decline("Busy that day", start);
        money.Refunds.Add(new RefundRecord(Guid.NewGuid(), booking.Id, Guid.NewGuid(), 5m, "USD", "test", RefundState.Pending, null, start, null));
        check("delete: a refund CamCare still owes blocks deletion",
            () => Deletion(customer).CheckAsync(ct).Result.Value!.Blockers.Single().Code == "refund_owed");
        money.Refunds.Clear();

        check("delete: the box must be ticked", () => Deletion(customer).DeleteAsync(new DeleteAccountRequest("Correct-horse-9", false), ct).Result.Failure?.Code == "account.confirm");
        check("delete: a wrong or missing password is refused",
            () => Deletion(customer).DeleteAsync(new DeleteAccountRequest("wrong", true), ct).Result.Failure?.Code == "account.password"
                  && Deletion(customer).DeleteAsync(new DeleteAccountRequest(null, true), ct).Result.Failure?.Code == "account.password");
        check("delete: an admin account cannot be deleted from here",
            () => Deletion(admin).CheckAsync(ct).Result.Value!.Blockers.Single().Code == "admin_account");

        var deleted = Deletion(customer).DeleteAsync(new DeleteAccountRequest("Correct-horse-9", true), ct).Result;
        check("delete: the customer is anonymised: \"Deleted user\", no email, phone or password, status deleted",
            () => deleted.IsSuccess && customer.Status == UserStatus.Deleted && customer.DisplayName == "Deleted user"
                  && customer.Email is null && customer.Phone is null && customer.PasswordHash is null);
        check("delete: the booking stays, with the address removed", () => m.Bookings.Contains(booking) && store.RedactedBookings.Contains(booking.Id));
        check("delete: deleting is written to the audit log", () => m.AuditEntries.Any(a => a.Action == "account.deleted" && a.EntityId == customer.Id));
        check("delete: a deleted account cannot be deleted again (not found)",
            () => Deletion(customer).CheckAsync(ct).Result.Failure?.Code == "user.not_found");

        earned.Add(new EarningLine(Guid.NewGuid(), "CC-1", BookingStatus.Completed, 40m, 4.8m, 35.2m, "USD", start));
        check("delete: a provider with earnings not paid out yet must wait for the payout",
            () => Deletion(provider).CheckAsync(ct).Result.Value!.Blockers.Any(b => b.Code == "unpaid_earnings"));
        earned[0] = earned[0] with { ReportableSince = clock.UtcNow };
        check("delete: earnings still held for the 7 days block it too, so the provider never loses them",
            () => Deletion(provider).CheckAsync(ct).Result.Value!.Blockers.Any(b => b.Code == "unpaid_earnings"));
        earned.Clear();
        var providerGone = Deletion(provider).DeleteAsync(new DeleteAccountRequest("Dara-password-1", true), ct).Result;
        check("delete: a provider leaves search, loses the business name, and their photo files are removed",
            () => providerGone.IsSuccess && m.Providers.All.Single(p => p.Id == provider.Id).Status == ProviderStatus.Suspended
                  && m.Providers.All.Single(p => p.Id == provider.Id).BusinessName == "Deleted provider"
                  && trust.Photos.Count == 0 && !files.Files.ContainsKey("provider-photos/p/1.jpg"));

        check("delete: an account made with a phone code confirms with the tick alone",
            () => Deletion(phoneOnly).CheckAsync(ct).Result.Value is { CanDelete: true, NeedsPassword: false }
                  && Deletion(phoneOnly).DeleteAsync(new DeleteAccountRequest(null, true), ct).Result.IsSuccess);

        // ---------- Settings ----------
        var settingsStore = new MemSettingsStore(users);
        PlatformSettingsHandler Settings(bool mfa = true) =>
            new(new TestUser(admin.Id, [Roles.Admin], mfa ? [AuthMethods.Password, AuthMethods.Mfa] : [AuthMethods.Password]), settingsStore, support, m, m, clock);

        check("settings: an admin without a second factor is refused", () => Settings(mfa: false).GetAsync(ct).Result.Failure?.Code == "auth.admin_mfa_required");
        var settings = Settings().GetAsync(ct).Result;
        check("settings: with no rule yet, the launch rate of 12% shows, with the cancellation rules and the payout day",
            () => settings.Value is { CommissionRate: 12m, FreeCancelHours: 3, LateCancelFeePercent: 20m, PayoutSchedule: "Every Monday" } && settings.Value.Support.Available);
        check("settings: a rate over 50%, below 0 or with 3 decimals is refused",
            () => BadRates.All(r => Settings().SetCommissionAsync(new CommissionRequest(r, "Change"), ct).Result.Failure?.Code == "settings.rate"));
        check("settings: a change needs a reason",
            () => Settings().SetCommissionAsync(new CommissionRequest(10m, " "), ct).Result.Failure?.Code == "settings.note");
        var changed = Settings().SetCommissionAsync(new CommissionRequest(10.5m, "Launch offer for January"), ct).Result;
        check("settings: the new rate applies from now, with who changed it and why, and is audited",
            () => changed.Value is { CommissionRate: 10.5m } && changed.Value.CommissionHistory[0].ChangedBy == "Admin"
                  && changed.Value.CommissionHistory[0].Note == "Launch offer for January" && m.AuditEntries.Any(a => a.Action == "settings.commission_changed"));

        // ---------- Exports ----------
        var exportQueries = new MemExportQueries();
        exportQueries.Payouts.Add(new PayoutExportRow(start, "Dara, Cool Air", 35.2m, "USD", "ABA-123", "Admin"));
        var adminUser = new TestUser(admin.Id, [Roles.Admin], [AuthMethods.Password, AuthMethods.Mfa]);
        var marks = new CamCare.Application.Features.Trust.ProviderMarks(money, new MemProviderChecks(m, money, new MemAttachments()), new RecordingAlerts());
        var moneyHandler = new AdminMoneyHandler(adminUser, m, payments, money, earnings, new JobSettlement(money, payments, marks), marks, new MemStorage(), m, m, new RecordingAlerts(), clock);
        ExportHandler Exports(bool mfa = true) =>
            new(new TestUser(admin.Id, [Roles.Admin], mfa ? [AuthMethods.Password, AuthMethods.Mfa] : [AuthMethods.Password]), exportQueries, moneyHandler, m, m, clock);

        check("exports: an admin without a second factor is refused", () => Exports(mfa: false).PayoutsAsync(null, null, ct).Result.Failure?.Code == "auth.admin_mfa_required");
        check("exports: an end before the start, or more than 366 days, is refused",
            () => Exports().PayoutsAsync(new DateOnly(2026, 12, 10), new DateOnly(2026, 12, 1), ct).Result.Failure?.Code == "export.range"
                  && Exports().BookingsAsync(new DateOnly(2025, 1, 1), new DateOnly(2026, 12, 31), ct).Result.Failure?.Code == "export.range");
        var payoutsCsv = Exports().PayoutsAsync(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31), ct).Result;
        var text = payoutsCsv.IsSuccess ? Encoding.UTF8.GetString(payoutsCsv.Value!.Content) : string.Empty;
        check("exports: the payout file has a header, the quoted provider name, the amount and the reference, and is named by its days",
            () => text.Contains("Paid on,Provider,Currency,Amount,Transfer reference,Paid by", StringComparison.Ordinal)
                  && text.Contains("\"Dara, Cool Air\",USD,35.20,ABA-123,Admin", StringComparison.Ordinal)
                  && payoutsCsv.Value!.FileName == "camcare-payouts-2026-12-01-to-2026-12-31.csv");
        check("exports: the days are Phnom Penh days (the range sent to the database starts at 00:00 +07:00)",
            () => exportQueries.LastFrom == new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.FromHours(7)) && exportQueries.LastTo == new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.FromHours(7)));
        check("exports: each export is written to the audit log (the payout file holds bank details)",
            () => m.AuditEntries.Any(a => a.Action == "export.payouts"));
        var due = Exports().PayoutsDueAsync(ct).Result;
        check("exports: the payouts-due file opens with its header even when nobody is owed",
            () => due.IsSuccess && Encoding.UTF8.GetString(due.Value!.Content).Contains("Provider,Phone,Bank or wallet,Account name,Account number", StringComparison.Ordinal));
    }

    private static PhoneNumber Phone(string raw) => PhoneNumber.TryParse(raw, out var phone) ? phone : throw new ArgumentException(raw);

    private static bool Throws(Action action)
    {
        try
        {
            action();
            return false;
        }
        catch (InvalidOperationException)
        {
            return true;
        }
    }
}

internal sealed class FixedEarnings(List<EarningLine> lines) : IEarningsSource
{
    public Task<IReadOnlyList<EarnedSum>> SumAsync(DateTimeOffset reportableSince, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<EarnedSum>>([]);
    public Task<IReadOnlyList<EarningLine>> ListAsync(Guid providerId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<EarningLine>>(lines.ToList());
}

/// <summary>Deleting accounts in memory, the way the SQL store does it.</summary>
internal sealed class MemAccountDeletionStore(MemMarket market, MemUsers users, MemMoneyStore money, MemTrustStore trust) : IAccountDeletionStore
{
    private static readonly BookingStatus[] Finished = [BookingStatus.Completed, BookingStatus.Declined, BookingStatus.Expired, BookingStatus.Rejected, BookingStatus.Cancelled, BookingStatus.Refunded];

    public HashSet<Guid> RedactedBookings { get; } = [];

    public Task<IReadOnlyList<string>> OpenBookingCodesAsync(Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<string>>(market.Bookings.Where(b => (b.CustomerId == userId || b.ProviderId == userId) && !Finished.Contains(b.Status))
            .Select(b => b.Code ?? "CC-0").ToList());

    public Task<IReadOnlyList<string>> RefundsOwedAsync(Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<string>>(money.Refunds.Where(r => r.State == RefundState.Pending && market.Bookings.Any(b => b.Id == r.BookingId && b.CustomerId == userId))
            .Select(r => market.Bookings.First(b => b.Id == r.BookingId).Code ?? "CC-0").Distinct().ToList());

    public Task<IReadOnlyList<string>> EraseAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var user = users.All.Single(u => u.Id == userId);
        Set(user, nameof(User.DisplayName), "Deleted user");
        Set(user, nameof(User.Phone), null);
        Set(user, nameof(User.Email), null);
        Set(user, nameof(User.PasswordHash), null);
        Set(user, nameof(User.TotpSecretProtected), null);
        Set(user, nameof(User.Status), UserStatus.Deleted);

        foreach (var booking in market.Bookings.Where(b => b.CustomerId == userId))
        {
            RedactedBookings.Add(booking.Id);
        }

        if (market.Providers.All.FirstOrDefault(p => p.Id == userId) is { } provider)
        {
            Set(provider, nameof(ProviderApplication.Status), ProviderStatus.Suspended);
            Set(provider, nameof(ProviderApplication.BusinessName), "Deleted provider");
            Set(provider, nameof(ProviderApplication.Bio), null);
        }

        var keys = trust.Photos.Where(p => p.ProviderId == userId).Select(p => p.FileKey).ToList();
        trust.Photos.RemoveAll(p => p.ProviderId == userId);
        return Task.FromResult<IReadOnlyList<string>>(keys);
    }

    private static void Set(object target, string property, object? value) => target.GetType().GetProperty(property)!.SetValue(target, value);
}

internal sealed class MemSettingsStore(MemUsers users) : ISettingsStore
{
    private readonly List<(decimal Rate, DateTimeOffset Since, Guid? By, string? Note)> _rules = [];

    public Task<IReadOnlyList<CommissionChange>> GlobalCommissionHistoryAsync(DateTimeOffset now, int take, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<CommissionChange>>(_rules.Where(r => r.Since <= now).OrderByDescending(r => r.Since).Take(take)
            .Select(r => new CommissionChange(r.Rate, r.Since, users.All.FirstOrDefault(u => u.Id == r.By)?.DisplayName, r.Note)).ToList());

    public Task AddGlobalCommissionAsync(decimal ratePercent, Guid adminId, string note, DateTimeOffset now, CancellationToken cancellationToken)
    {
        _rules.Add((ratePercent, now, adminId, note));
        return Task.CompletedTask;
    }
}

internal sealed class MemExportQueries : IExportQueries
{
    public List<PayoutExportRow> Payouts { get; } = [];

    public List<BookingExportRow> Bookings { get; } = [];

    public DateTimeOffset LastFrom { get; private set; }

    public DateTimeOffset LastTo { get; private set; }

    public Task<IReadOnlyList<PayoutExportRow>> PayoutsAsync(DateTimeOffset since, DateTimeOffset until, CancellationToken cancellationToken)
    {
        (LastFrom, LastTo) = (since, until);
        return Task.FromResult<IReadOnlyList<PayoutExportRow>>(Payouts.Where(p => p.PaidAt >= since && p.PaidAt < until).ToList());
    }

    public Task<IReadOnlyList<BookingExportRow>> CompletedBookingsAsync(DateTimeOffset since, DateTimeOffset until, CancellationToken cancellationToken)
    {
        (LastFrom, LastTo) = (since, until);
        return Task.FromResult<IReadOnlyList<BookingExportRow>>(Bookings.Where(b => b.CompletedAt >= since && b.CompletedAt < until).ToList());
    }
}
