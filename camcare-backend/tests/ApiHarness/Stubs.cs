using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using CamCare.Application.Abstractions;
using CamCare.Application.Auth;
using CamCare.Domain;
using CamCare.Domain.Auth;
using CamCare.Domain.Bookings;
using CamCare.Domain.Catalog;
using CamCare.Domain.Providers;
using CamCare.Infrastructure.Security;

namespace CamCare.Api.Infrastructure
{
    public static class JwtAuthExtensions
    {
        public static IServiceCollection AddJwtAuthentication(this IServiceCollection services, IConfiguration configuration)
        {
            services.AddAuthentication("Test").AddScheme<AuthenticationSchemeOptions, TestAuthHandler>("Test", null);
            return services;
        }
    }

    public static class OpenApiExtensions
    {
        public static IServiceCollection AddOpenApiDocs(this IServiceCollection services) => services;
        public static WebApplication UseOpenApiDocs(this WebApplication app) => app;
    }

    /// <summary>"Authorization: Bearer test.{userId}.{role+role}.{method+method}" signs the caller in.</summary>
    public sealed class TestAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var header = Request.Headers.Authorization.ToString();
            if (!header.StartsWith("Bearer test.", StringComparison.Ordinal))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            var parts = header["Bearer ".Length..].Split('.');
            var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, parts[1]) };
            claims.AddRange(parts[2].Split('+', StringSplitOptions.RemoveEmptyEntries).Select(r => new Claim(ClaimTypes.Role, r)));
            if (parts.Length > 3)
            {
                claims.AddRange(parts[3].Split('+', StringSplitOptions.RemoveEmptyEntries).Select(m => new Claim("amr", m)));
            }

            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, "Test"));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, "Test")));
        }
    }
}

namespace CamCare.Infrastructure
{
    public static class DependencyInjection
    {
        public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
        {
            var market = new MemMarket();
            var clock = new HarnessClock();

            // The same four categories and rules as the database seed.
            market.Categories.Add(Category.Create("AC repair and service", null, null, BookingType.QuoteBased, 1, ["national_id", "certificate_or_reference"]));
            market.Categories.Add(Category.Create("Plumbing", null, null, BookingType.QuoteBased, 2, ["national_id", "certificate_or_reference"]));
            market.Categories.Add(Category.Create("Electrical", null, null, BookingType.QuoteBased, 3, ["national_id", "certificate_or_reference"]));
            market.Categories.Add(Category.Create("Home cleaning", null, null, BookingType.FixedPrice, 4, ["national_id", "certificate_or_reference"]));

            // Like AdminSeeder: the first admin from Seed:AdminEmail and Seed:AdminPassword.
            var users = new MemUsers();
            var passwords = new Pbkdf2PasswordHasher();
            if (configuration["Seed:AdminEmail"] is { Length: > 0 } email && configuration["Seed:AdminPassword"] is { Length: > 0 } password)
            {
                users.All.Add(User.RegisterAdmin(email, passwords.Hash(password), "Admin", DateTimeOffset.UtcNow));
            }

            var sender = new HarnessSender();
            services.AddSingleton(sender);
            services.AddSingleton(market);
            services.AddSingleton<IClock>(clock);
            services.AddSingleton(clock);
            services.AddSingleton<ICatalogRepository>(market);
            services.AddSingleton<IScheduleRepository>(market);
            services.AddSingleton<IBookingRepository>(market);
            services.AddSingleton<IExtraWorkRepository>(market.Extras);
            services.AddSingleton<IQuotationRepository>(market);
            services.AddSingleton<ICommissionRates>(market);
            services.AddSingleton<IProviderSearch>(market);
            services.AddSingleton<IProviderDirectory>(market);
            services.AddSingleton<IAuditLog>(market);
            services.AddSingleton<IUnitOfWork>(market);
            services.AddSingleton<CamCare.Application.Features.Bookings.IBookingLabelSource>(new MemBookingLabels(market));
            services.AddSingleton<IProviderApplicationRepository>(new HarnessProviders(market));
            services.AddSingleton<ICatalogReadStore>(sp => new MarketCategoryList(market));
            services.AddSingleton<IUserRepository>(users);
            services.AddSingleton<IOtpRepository, MemOtps>();
            services.AddSingleton<IRefreshTokenRepository, MemTokens>();
            services.AddSingleton<IOtpSender>(sender);
            var mail = new HarnessEmail();
            services.AddSingleton(mail);
            services.AddSingleton<CamCare.Application.Features.Auth.IEmailSender>(mail);
            services.AddSingleton<CamCare.Application.Features.Auth.IPasswordResetStore, MemResets>();
            services.AddSingleton<IAccessTokenIssuer, HarnessIssuer>();
            services.AddSingleton<ITotpSecretProtector, MemProtector>();
            services.AddSingleton<ISecretHasher>(new SecretHasher(new byte[32]));
            services.AddSingleton<IPasswordHasher>(passwords);
            services.AddSingleton<ISecureRandom, SecureRandom>();
            services.AddSingleton(new AuthSettings(TimeSpan.FromMinutes(15), TimeSpan.FromDays(30)));
            services.AddHealthChecks();
            // Payments: the same development simulator the real API uses until a Bakong token is set.
            var payments = new MemPayments(market);
            services.AddSingleton<IPaymentRepository>(payments);
            
            var reviews = new MemReviews(market, users);
            services.AddSingleton<CamCare.Application.Features.Reviews.IReviewStore>(reviews);
            var attachments = new MemAttachments();
            var money = new MemMoneyStore(market, payments, users, attachments);
            services.AddSingleton<CamCare.Application.Features.Marketplace.IEarningsSource>(new MemEarnings(market, payments, money));
            var trust = new MemTrustStore(market, users, reviews);
            services.AddSingleton<CamCare.Application.Features.Trust.ITrustStore>(trust);
            services.AddSingleton<CamCare.Application.Features.MoneySafety.IMoneyStore>(money);
            services.AddSingleton<CamCare.Application.Features.Trust.IProviderCheckStore>(new MemProviderChecks(market, money, attachments));

            // Step 3: deleting accounts, settings, exports and the Help contacts.
            services.AddSingleton<CamCare.Application.Features.Accounts.IAccountDeletionStore>(new MemAccountDeletionStore(market, users, money, trust));
            services.AddSingleton<CamCare.Application.Features.Admin.ISettingsStore>(new MemSettingsStore(users));
            services.AddSingleton<CamCare.Application.Features.Admin.IExportQueries>(new MemExportQueries());
            services.AddSingleton(CamCare.Application.Features.Admin.SupportSettings.From("CamCareSupport", "help@camcare.example", "Every day, 8:00 to 20:00"));
            services.AddSingleton<CamCare.Application.Features.Admin.IAdminQueries>(new MemAdminQueries(market, users));
            services.AddSingleton<CamCare.Infrastructure.Payments.SimulatedKhqrGateway>();
            services.AddSingleton<IKhqrGateway>(sp => sp.GetRequiredService<CamCare.Infrastructure.Payments.SimulatedKhqrGateway>());
            services.AddSingleton<IPaymentSimulator>(sp => sp.GetRequiredService<CamCare.Infrastructure.Payments.SimulatedKhqrGateway>());
            services.AddSingleton(new KhqrMerchant("camcare@devb", "CamCare", "Phnom Penh"));
            services.AddSingleton<IChatRepository>(new MemChats(market));
            services.AddSingleton<IAttachmentRepository>(attachments);
            var files = new CamCare.Infrastructure.Storage.LocalFileStorage(Path.Combine(Path.GetTempPath(), "camcare-harness-files"), 50L * 1024 * 1024,
                new Uri("http://127.0.0.1:5099/"), new byte[32], () => DateTimeOffset.UtcNow);
            services.AddSingleton<IFileStorage>(files);
            services.AddSingleton<ISignedFileReader>(files);
            // Alerts: the inbox in memory, and a fake Telegram that records what the bot sends.
            services.AddSingleton<CamCare.Application.Features.Alerts.INotificationStore, MemNotificationStore>();
            services.AddSingleton<CamCare.Application.Features.Alerts.IAlertProblems, ListAlertProblems>();
            services.AddSingleton(new CamCare.Application.Features.Alerts.TelegramSettings("123456:ABCDEFGHIJKLMNOPQRSTUVWXYZabcdef1234", "camcare_test_bot"));
            services.AddSingleton<FakeTelegram>();
            services.AddSingleton<CamCare.Application.Features.Alerts.ITelegramApi>(sp => sp.GetRequiredService<FakeTelegram>());
            services.AddSingleton<IStartupFilter, TestRoutes>();
            return services;
        }
    }

    /// <summary>Real time, which /test/advance can move forward.</summary>
    internal sealed class HarnessClock : IClock
    {
        private TimeSpan _offset;

        public DateTimeOffset UtcNow => DateTimeOffset.UtcNow + _offset;

        public void Advance(TimeSpan by) => _offset += by;
    }

    /// <summary>Issues "test." tokens that TestAuthHandler accepts, carrying the user's real roles and sign-in methods.</summary>
    internal sealed class HarnessIssuer : IAccessTokenIssuer
    {
        public AccessToken Issue(User user, IReadOnlyCollection<string> methods, DateTimeOffset now) =>
            new($"test.{user.Id}.{string.Join('+', user.Roles.Select(Roles.Name))}.{string.Join('+', methods)}", now.AddMinutes(15));
    }

    internal sealed class HarnessSender : IOtpSender
    {
        private readonly Dictionary<string, string> _codes = new(StringComparer.Ordinal);

        public Task SendAsync(PhoneNumber phone, string code, CancellationToken ct)
        {
            lock (_codes) { _codes[phone.E164] = code; }
            return Task.CompletedTask;
        }

        public string? Last(string phone)
        {
            lock (_codes) { return _codes.GetValueOrDefault(phone); }
        }
    }

    /// <summary>Keeps the last email per address; the code is the last word of the subject.</summary>
    internal sealed class HarnessEmail : CamCare.Application.Features.Auth.IEmailSender
    {
        private readonly Dictionary<string, (string Subject, string Body)> _mail = new(StringComparer.OrdinalIgnoreCase);

        public int Count { get; private set; }

        public Task SendAsync(string recipient, string subject, string body, CancellationToken cancellationToken)
        {
            lock (_mail) { _mail[recipient] = (subject, body); Count++; }
            return Task.CompletedTask;
        }

        public string? LastCode(string to)
        {
            lock (_mail) { return _mail.TryGetValue(to, out var m) ? m.Subject.Split(' ')[^1] : null; }
        }
    }

    internal sealed class MemResets : CamCare.Application.Features.Auth.IPasswordResetStore
    {
        private sealed class Row
        {
            public Guid Id { get; init; }
            public Guid UserId { get; init; }
            public string Hash { get; init; } = "";
            public DateTimeOffset Expires { get; init; }
            public DateTimeOffset Created { get; init; }
            public int Attempts { get; set; }
            public DateTimeOffset? Consumed { get; set; }
        }

        private readonly List<Row> _rows = [];

        public Task AddAsync(Guid userId, string codeHash, DateTimeOffset expiresAt, DateTimeOffset now, CancellationToken ct)
        {
            lock (_rows) { _rows.Add(new Row { Id = Guid.NewGuid(), UserId = userId, Hash = codeHash, Expires = expiresAt, Created = now }); }
            return Task.CompletedTask;
        }

        public Task<CamCare.Application.Features.Auth.ResetCode?> FindOpenAsync(Guid userId, DateTimeOffset now, CancellationToken ct)
        {
            lock (_rows)
            {
                var r = _rows.Where(x => x.UserId == userId && x.Consumed is null && x.Expires > now && x.Attempts < CamCare.Application.Features.Auth.ResetPasswordHandler.MaxAttempts)
                    .OrderByDescending(x => x.Created).FirstOrDefault();
                return Task.FromResult(r is null ? null : new CamCare.Application.Features.Auth.ResetCode(r.Id, r.Hash, r.Attempts, r.Expires));
            }
        }

        public Task RecordAttemptAsync(Guid id, CancellationToken ct)
        {
            lock (_rows) { _rows.First(x => x.Id == id).Attempts++; }
            return Task.CompletedTask;
        }

        public Task<bool> ConsumeAsync(Guid id, DateTimeOffset now, CancellationToken ct)
        {
            lock (_rows)
            {
                var r = _rows.First(x => x.Id == id);
                if (r.Consumed is not null) { return Task.FromResult(false); }
                r.Consumed = now;
                return Task.FromResult(true);
            }
        }

        public Task<int> CountSinceAsync(Guid userId, DateTimeOffset since, CancellationToken ct)
        {
            lock (_rows) { return Task.FromResult(_rows.Count(x => x.UserId == userId && x.Created >= since)); }
        }

        public Task<DateTimeOffset?> LastCreatedAsync(Guid userId, CancellationToken ct)
        {
            lock (_rows) { return Task.FromResult(_rows.Where(x => x.UserId == userId).Select(x => (DateTimeOffset?)x.Created).Max()); }
        }
    }

    /// <summary>Provider applications kept in the market's list, checked against the market's categories.</summary>
    internal sealed class HarnessProviders(MemMarket market) : IProviderApplicationRepository
    {
        public Task<ProviderApplication?> FindAsync(Guid id, CancellationToken ct) => market.Providers.FindAsync(id, ct);
        public Task AddAsync(ProviderApplication a, CancellationToken ct) => market.Providers.AddAsync(a, ct);
        public Task<IReadOnlyList<PendingApplicationSummary>> ListPendingAsync(CancellationToken ct) => market.Providers.ListPendingAsync(ct);
        public Task<(IReadOnlyList<DecidedApplicationSummary> Items, int Total)> ListDecidedAsync(bool approved, string? search, int page, int pageSize, CancellationToken ct) =>
            market.Providers.ListDecidedAsync(approved, search, page, pageSize, ct);
        public Task<int> CountActiveCategoriesAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct) =>
            Task.FromResult(market.Categories.Count(c => c.IsActive && ids.Contains(c.Id)));
        public Task<IReadOnlyCollection<string>> RequiredDocTypesAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct) =>
            Task.FromResult<IReadOnlyCollection<string>>(market.Categories.Where(c => ids.Contains(c.Id))
                .SelectMany(c => c.DocumentRules).Where(r => r.IsRequired).Select(r => r.DocType).Distinct().ToList());
    }

    internal sealed class MarketCategoryList(MemMarket market) : ICatalogReadStore
    {
        public Task<IReadOnlyList<CategoryRecord>> ListActiveCategoriesAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<CategoryRecord>>(market.Categories.Where(c => c.IsActive).OrderBy(c => c.SortOrder)
                .Select(c => new CategoryRecord(c.Id, c.NameEn, c.NameKm, c.DefaultBookingType, c.SortOrder)).ToList());
    }

    /// <summary>Test-only routes under /test: verify a provider, move the clock, run the time limits, read the last code.</summary>
    internal sealed class TestRoutes : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (ctx, nxt) =>
            {
                var path = ctx.Request.Path.Value ?? string.Empty;
                if (!path.StartsWith("/test/", StringComparison.Ordinal))
                {
                    await nxt();
                    return;
                }

                var market = ctx.RequestServices.GetRequiredService<MemMarket>();
                var clock = ctx.RequestServices.GetRequiredService<HarnessClock>();
                var seg = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
                switch (seg[1])
                {
                    case "provider": // /test/provider/{id}/{verified}/{categoryIds,comma}
                        market.AddProvider(Guid.Parse(seg[2]), "Provider " + seg[2][..4], seg[3] == "true", Guid.NewGuid(), clock.UtcNow,
                            seg[4].Split(',').Select(Guid.Parse).ToArray());
                        break;
                    case "advance": // /test/advance/{minutes}
                        clock.Advance(TimeSpan.FromMinutes(int.Parse(seg[2])));
                        break;
                    case "timeouts": // runs the job the background worker runs every minute
                        var changed = await ctx.RequestServices.GetRequiredService<CamCare.Application.Features.Bookings.ProcessTimeoutsHandler>().HandleAsync(ctx.RequestAborted);
                        var late = ctx.RequestServices.GetRequiredService<CamCare.Application.Features.Bookings.LateJobsHandler>();
                        await late.RemindAsync(ctx.RequestAborted);
                        await late.AskAsync(ctx.RequestAborted);
                        foreach (var id in await late.ListUnansweredAsync(ctx.RequestAborted))
                        {
                            await late.ToAdminAsync(id, ctx.RequestAborted);
                        }

                        var problems = ctx.RequestServices.GetRequiredService<CamCare.Application.Features.MoneySafety.ProblemHandler>();
                        foreach (var id in await problems.ListUnansweredNobodyCameAsync(ctx.RequestAborted))
                        {
                            await problems.CloseUnansweredAsync(id, ctx.RequestAborted);
                        }

                        await ctx.Response.WriteAsJsonAsync(new { changed });
                        return;
                    case "otp": // /test/otp/{phone}: the last one-time code sent to that phone
                        await ctx.Response.WriteAsJsonAsync(new { code = ctx.RequestServices.GetRequiredService<HarnessSender>().Last(Uri.UnescapeDataString(seg[2])) });
                        return;
                    case "email": // /test/email/{address}: the last code emailed to that address
                        await ctx.Response.WriteAsJsonAsync(new { code = ctx.RequestServices.GetRequiredService<HarnessEmail>().LastCode(Uri.UnescapeDataString(seg[2])) });
                        return;
                    case "telegram": // /test/telegram/{update/{chat}/{text} | deliver | sent/{chat} | block/{chat}}
                        var fake = ctx.RequestServices.GetRequiredService<FakeTelegram>();
                        switch (seg[2])
                        {
                            case "update":
                                await ctx.RequestServices.GetRequiredService<CamCare.Application.Features.Alerts.TelegramBotHandler>()
                                    .HandleAsync(new CamCare.Application.Features.Alerts.TelegramUpdate(1, long.Parse(seg[3]), Uri.UnescapeDataString(seg[4])), ctx.RequestAborted);
                                await ctx.Response.WriteAsJsonAsync(new { reply = fake.Last(long.Parse(seg[3])) });
                                return;
                            case "deliver":
                                var sent = await ctx.RequestServices.GetRequiredService<CamCare.Application.Features.Alerts.TelegramDeliveryHandler>().HandleAsync(ctx.RequestAborted);
                                await ctx.Response.WriteAsJsonAsync(new { sent });
                                return;
                            case "sent":
                                await ctx.Response.WriteAsJsonAsync(new { messages = fake.SentTo(long.Parse(seg[3])) });
                                return;
                            case "block":
                                fake.Blocked.Add(long.Parse(seg[3]));
                                break;
                        }

                        break;
                    case "now":
                        break;
                }

                await ctx.Response.WriteAsJsonAsync(new { now = clock.UtcNow });
            });
            next(app);
        };
    }

    /// <summary>Earnings from the in-memory ledger, like the database query.</summary>
    internal sealed class MemEarnings(MemMarket market, MemPayments payments, MemMoneyStore money) : CamCare.Application.Features.Marketplace.IEarningsSource
    {
        public async Task<IReadOnlyList<CamCare.Application.Features.Marketplace.EarnedSum>> SumAsync(DateTimeOffset reportableSince, CancellationToken cancellationToken)
        {
            var sums = new List<CamCare.Application.Features.Marketplace.EarnedSum>();
            foreach (var id in payments.Ledger.Where(l => l.AccountType == LedgerAccount.Provider && l.AccountId != null).Select(l => l.AccountId!.Value).Distinct().ToList())
            {
                sums.AddRange((await ListAsync(id, cancellationToken))
                    .Where(l => CamCare.Application.Features.Marketplace.EarningsHandler.StateOf(l) == CamCare.Application.Features.Marketplace.EarningState.Earned)
                    .GroupBy(l => l.Currency)
                    .Select(g => new CamCare.Application.Features.Marketplace.EarnedSum(id, g.Key, g.Sum(l => l.Earnings),
                        g.Where(l => l.ReportableSince is not { } since || since < reportableSince).Sum(l => l.Earnings))));
            }

            return sums;
        }

        // Like the SQL: one line per booking, with what the provider keeps after refunds and CamCare's commission after refunds.
        public Task<IReadOnlyList<CamCare.Application.Features.Marketplace.EarningLine>> ListAsync(Guid providerId, CancellationToken cancellationToken)
        {
            static decimal Signed(CamCare.Domain.Payments.LedgerEntry l) => l.Direction == LedgerDirection.Credit ? l.Amount : -l.Amount;
            var lines = payments.Ledger
                .Where(l => l.AccountType == LedgerAccount.Provider && l.AccountId == providerId && l.BookingId != null
                    && l.EntryType is LedgerEntryType.ProviderEarning or LedgerEntryType.Refund)
                .GroupBy(l => l.BookingId!.Value)
                .Select(g =>
                {
                    var booking = market.Bookings.First(b => b.Id == g.Key);
                    var earnings = g.Sum(Signed);
                    var commission = payments.Ledger.Where(l => l.AccountType == LedgerAccount.Platform && l.BookingId == g.Key
                        && l.EntryType is LedgerEntryType.PlatformCommission or LedgerEntryType.Refund).Sum(Signed);
                    var paidAt = g.Where(l => l.EntryType == LedgerEntryType.ProviderEarning).Min(l => l.CreatedAt);
                    return new CamCare.Application.Features.Marketplace.EarningLine(booking.Id, booking.Code, booking.Status,
                        booking.Total ?? earnings + commission, commission, earnings, booking.Currency, paidAt)
                    {
                        ReportableSince = booking.Status == BookingStatus.Completed && !money.Disputes.Any(d => d.BookingId == booking.Id) ? booking.StatusChangedAt : null,
                    };
                })
                .OrderByDescending(l => l.PaidAt)
                .ToList();
            return Task.FromResult<IReadOnlyList<CamCare.Application.Features.Marketplace.EarningLine>>(lines);
        }
    }

    /// <summary>
    /// Reviews in memory, with the database's rules: one per booking, only of a completed booking by its customer
    /// (the trigger), and the provider's rating average and count refreshed after each one (the other trigger).
    /// </summary>
    internal sealed class MemReviews(MemMarket market, MemUsers users) : CamCare.Application.Features.Reviews.IReviewStore, IMemReviewBook
    {
        public List<(Guid Id, CamCare.Application.Features.Reviews.NewReview Review)> All { get; } = [];

        public Dictionary<Guid, (string Reason, Guid? By, DateTimeOffset At)> Hidden { get; } = [];

        public Task<CamCare.Application.Features.Reviews.MyReview?> FindForBookingAsync(Guid bookingId, CancellationToken ct) =>
            Task.FromResult(All.Where(r => r.Review.BookingId == bookingId)
                .Select(r => new CamCare.Application.Features.Reviews.MyReview(r.Review.Rating, r.Review.Comment, r.Review.CreatedAt) { Reasons = r.Review.Reasons }).FirstOrDefault());

        public Task<bool> AddAsync(CamCare.Application.Features.Reviews.NewReview review, CancellationToken ct)
        {
            var booking = market.Bookings.FirstOrDefault(b => b.Id == review.BookingId);
            if (booking is null || booking.Status != BookingStatus.Completed || booking.CustomerId != review.CustomerId || booking.ProviderId != review.ProviderId)
            {
                throw new InvalidOperationException("only the customer of a completed booking can review it");
            }

            if (All.Any(r => r.Review.BookingId == review.BookingId))
            {
                return Task.FromResult(false);
            }

            All.Add((Guid.NewGuid(), review));
            Refresh(review.ProviderId);
            return Task.FromResult(true);
        }

        /// <summary>The rating trigger: average and count of the visible reviews.</summary>
        public void Refresh(Guid providerId)
        {
            var mine = All.Where(r => r.Review.ProviderId == providerId && !Hidden.ContainsKey(r.Id)).ToList();
            var provider = market.Providers.All.First(p => p.Id == providerId);
            typeof(ProviderApplication).GetProperty(nameof(ProviderApplication.RatingCount))!.SetValue(provider, mine.Count);
            typeof(ProviderApplication).GetProperty(nameof(ProviderApplication.RatingAvg))!.SetValue(provider, mine.Count == 0 ? 0m : Math.Round((decimal)mine.Average(r => r.Review.Rating), 2));
        }

        public Task<(IReadOnlyList<CamCare.Application.Features.Reviews.ReviewRecord> Items, int Total)> ListForProviderAsync(Guid providerId, int skip, int take, CancellationToken ct)
        {
            var mine = All.Where(r => r.Review.ProviderId == providerId && !Hidden.ContainsKey(r.Id)).OrderByDescending(r => r.Review.CreatedAt).ThenBy(r => r.Id).ToList();
            var items = mine.Skip(skip).Take(take).Select(r =>
            {
                var booking = market.Bookings.First(b => b.Id == r.Review.BookingId);
                var service = market.Services.FirstOrDefault(s => s.Id == booking.ServiceId);
                var author = users.All.FirstOrDefault(u => u.Id == r.Review.CustomerId);
                var name = author?.Status == UserStatus.Deleted ? null : author?.DisplayName;
                return new CamCare.Application.Features.Reviews.ReviewRecord(r.Id, name, r.Review.Rating, r.Review.Comment, service?.TitleEn, service?.TitleKm, r.Review.CreatedAt) { Reasons = r.Review.Reasons };
            }).ToList();
            return Task.FromResult<(IReadOnlyList<CamCare.Application.Features.Reviews.ReviewRecord>, int)>((items, mine.Count));
        }

        public Task<int> CountCompletedJobsAsync(Guid providerId, CancellationToken ct) =>
            Task.FromResult(market.Bookings.Count(b => b.ProviderId == providerId && b.Status == BookingStatus.Completed));
    }

    /// <summary>The admin console's queries over the in-memory stores, matching the SQL version's rules.</summary>
    internal sealed class MemAdminQueries(MemMarket market, MemUsers users) : CamCare.Application.Features.Admin.IAdminQueries
    {
        private string CustomerName(Guid id) => users.All.FirstOrDefault(u => u.Id == id)?.DisplayName ?? "Customer";

        private string ProviderName(Guid id) => market.Providers.All.FirstOrDefault(p => p.Id == id)?.BusinessName ?? "Provider";

        private static bool Matches(string? search, params string?[] values)
        {
            if (search is null) return true;
            var digits = new string(search.Where(char.IsDigit).ToArray());
            var phone = digits.Length >= 6 && digits.StartsWith('0') ? "+855" + digits[1..] : digits.Length >= 6 ? digits : search;
            return values.Any(v => v is not null && (v.Contains(search, StringComparison.OrdinalIgnoreCase) || v.Contains(phone, StringComparison.OrdinalIgnoreCase)));
        }

        public Task<(IReadOnlyList<CamCare.Application.Features.Admin.AdminBookingRow> Items, int Total)> BookingsAsync(CamCare.Application.Features.Admin.AdminBookingQuery query, CancellationToken cancellationToken)
        {
            var all = market.Bookings.Where(b => query.Status is null || b.Status == query.Status)
                .Where(b => Matches(query.Search, b.Code, CustomerName(b.CustomerId), users.All.FirstOrDefault(u => u.Id == b.CustomerId)?.Phone, ProviderName(b.ProviderId)))
                .OrderByDescending(b => b.CreatedAt).ToList();
            var items = all.Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
                .Select(b => new CamCare.Application.Features.Admin.AdminBookingRow(b.Id, b.Code, b.Status, b.BookingType,
                    market.Services.FirstOrDefault(s => s.Id == b.ServiceId)?.TitleEn ?? "Service", b.CustomerId, CustomerName(b.CustomerId),
                    b.ProviderId, ProviderName(b.ProviderId), b.ScheduledStart, b.Total, b.Currency, b.CreatedAt)).ToList();
            return Task.FromResult<(IReadOnlyList<CamCare.Application.Features.Admin.AdminBookingRow>, int)>((items, all.Count));
        }

        public Task<(IReadOnlyList<CamCare.Application.Features.Admin.AdminPaymentRow> Items, int Total)> PaymentsAsync(CamCare.Application.Features.Admin.AdminPaymentQuery query, CancellationToken cancellationToken)
        {
            var all = market.Payments.Where(p => query.Status is null || p.Status == query.Status)
                .Select(p => (Payment: p, Booking: market.Bookings.First(b => b.Id == p.BookingId)))
                .Where(x => Matches(query.Search, x.Booking.Code, x.Payment.GatewayRef, CustomerName(x.Booking.CustomerId), ProviderName(x.Booking.ProviderId)))
                .OrderByDescending(x => x.Payment.CreatedAt).ToList();
            var items = all.Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
                .Select(x => new CamCare.Application.Features.Admin.AdminPaymentRow(x.Payment.Id, x.Booking.Id, x.Booking.Code, x.Payment.Method, x.Payment.Status,
                    x.Payment.Amount, x.Payment.Currency, market.Extras.CommissionOf(x.Payment, x.Booking), x.Payment.GatewayRef, CustomerName(x.Booking.CustomerId),
                    ProviderName(x.Booking.ProviderId), x.Payment.CreatedAt, x.Payment.PaidAt)).ToList();
            return Task.FromResult<(IReadOnlyList<CamCare.Application.Features.Admin.AdminPaymentRow>, int)>((items, all.Count));
        }

        private CamCare.Application.Features.Admin.AdminUserRow Row(User u)
        {
            var provider = market.Providers.All.FirstOrDefault(p => p.Id == u.Id);
            return new(u.Id, u.DisplayName, u.Phone, u.Email, u.Roles.ToList(), u.Status, provider?.Status, provider?.BusinessName, u.CreatedAt);
        }

        public Task<(IReadOnlyList<CamCare.Application.Features.Admin.AdminUserRow> Items, int Total)> UsersAsync(CamCare.Application.Features.Admin.AdminUserQuery query, CancellationToken cancellationToken)
        {
            var all = users.All.Where(u => u.Status != UserStatus.Deleted)
                .Where(u => query.Status is null || u.Status == query.Status)
                .Where(u => query.Role is null || u.HasRole(query.Role.Value))
                .Where(u => Matches(query.Search, u.DisplayName, u.Phone, u.Email, market.Providers.All.FirstOrDefault(p => p.Id == u.Id)?.BusinessName))
                .OrderByDescending(u => u.CreatedAt).ToList();
            var items = all.Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).Select(Row).ToList();
            return Task.FromResult<(IReadOnlyList<CamCare.Application.Features.Admin.AdminUserRow>, int)>((items, all.Count));
        }

        public Task<CamCare.Application.Features.Admin.AdminUserRow?> UserAsync(Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(users.All.FirstOrDefault(u => u.Id == userId) is { } u ? Row(u) : null);

        public Task<IReadOnlyDictionary<BookingStatus, int>> BookingCountsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<BookingStatus, int>>(market.Bookings.GroupBy(b => b.Status).ToDictionary(g => g.Key, g => g.Count()));

        /// <summary>Like Npgsql: a timestamptz parameter with a non-zero offset is refused.</summary>
        private static DateTimeOffset Utc(DateTimeOffset value) => value.Offset == TimeSpan.Zero ? value
            : throw new InvalidOperationException("Cannot write DateTimeOffset with a non-zero offset to PostgreSQL type 'timestamp with time zone' (Npgsql rule, emulated).");

        public Task<IReadOnlyList<CamCare.Application.Features.Admin.BookingFact>> BookingsCreatedSinceAsync(DateTimeOffset since, CancellationToken cancellationToken) =>
            Utc(since) == since ? Task.FromResult<IReadOnlyList<CamCare.Application.Features.Admin.BookingFact>>(market.Bookings.Where(b => b.CreatedAt >= since)
                .Select(b => new CamCare.Application.Features.Admin.BookingFact(b.Status, b.CreatedAt) { RespondBy = b.RespondBy }).ToList()) : throw new InvalidOperationException();

        public Task<IReadOnlyList<CamCare.Application.Features.Admin.PaymentFact>> PaymentsPaidSinceAsync(DateTimeOffset since, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<CamCare.Application.Features.Admin.PaymentFact>>(market.Payments
                .Where(p => p.Status == PaymentStatus.Succeeded && p.PaidAt >= Utc(since))
                .Select(p => new CamCare.Application.Features.Admin.PaymentFact(p.Amount, p.Currency,
                    market.Extras.CommissionOf(p, market.Bookings.First(b => b.Id == p.BookingId)) ?? 0m, p.PaidAt!.Value)).ToList());

        public Task<CamCare.Application.Features.Admin.UserCounts> UserCountsAsync(DateTimeOffset newSince, CancellationToken cancellationToken) =>
            Task.FromResult(new CamCare.Application.Features.Admin.UserCounts(
                users.All.Count(u => u.Status != UserStatus.Deleted && u.HasRole(UserRole.Customer)),
                market.Providers.All.Count(p => p.Status == ProviderStatus.Verified),
                users.All.Count(u => u.Status != UserStatus.Deleted && u.CreatedAt >= Utc(newSince))));
    }
}
