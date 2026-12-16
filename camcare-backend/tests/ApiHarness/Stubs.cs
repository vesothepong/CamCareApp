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
            services.AddSingleton<CamCare.Application.Features.Marketplace.IEarningsSource>(new MemEarnings(market, payments));
            services.AddSingleton<CamCare.Infrastructure.Payments.SimulatedKhqrGateway>();
            services.AddSingleton<IKhqrGateway>(sp => sp.GetRequiredService<CamCare.Infrastructure.Payments.SimulatedKhqrGateway>());
            services.AddSingleton<IPaymentSimulator>(sp => sp.GetRequiredService<CamCare.Infrastructure.Payments.SimulatedKhqrGateway>());
            services.AddSingleton(new KhqrMerchant("camcare@devb", "CamCare", "Phnom Penh"));
            services.AddSingleton<IChatRepository>(new MemChats(market));
            services.AddSingleton<IAttachmentRepository>(new MemAttachments());
            var files = new CamCare.Infrastructure.Storage.LocalFileStorage(Path.Combine(Path.GetTempPath(), "camcare-harness-files"), 50L * 1024 * 1024,
                new Uri("http://127.0.0.1:5099/"), new byte[32], () => DateTimeOffset.UtcNow);
            services.AddSingleton<IFileStorage>(files);
            services.AddSingleton<ISignedFileReader>(files);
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

    /// <summary>Provider applications kept in the market's list, checked against the market's categories.</summary>
    internal sealed class HarnessProviders(MemMarket market) : IProviderApplicationRepository
    {
        public Task<ProviderApplication?> FindAsync(Guid id, CancellationToken ct) => market.Providers.FindAsync(id, ct);
        public Task AddAsync(ProviderApplication a, CancellationToken ct) => market.Providers.AddAsync(a, ct);
        public Task<IReadOnlyList<PendingApplicationSummary>> ListPendingAsync(CancellationToken ct) => market.Providers.ListPendingAsync(ct);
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
                        await ctx.Response.WriteAsJsonAsync(new { changed });
                        return;
                    case "otp": // /test/otp/{phone}: the last one-time code sent to that phone
                        await ctx.Response.WriteAsJsonAsync(new { code = ctx.RequestServices.GetRequiredService<HarnessSender>().Last(Uri.UnescapeDataString(seg[2])) });
                        return;
                    case "now":
                        break;
                }

                await ctx.Response.WriteAsJsonAsync(new { now = clock.UtcNow });
            });
            next(app);
        };
    }

    /// <summary>Earnings from the in-memory ledger, like the database query.</summary>
    internal sealed class MemEarnings(MemMarket market, MemPayments payments) : CamCare.Application.Features.Marketplace.IEarningsSource
    {
        public Task<IReadOnlyList<CamCare.Application.Features.Marketplace.EarningLine>> ListAsync(Guid providerId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<CamCare.Application.Features.Marketplace.EarningLine>>(payments.Ledger
                .Where(l => l.AccountType == LedgerAccount.Provider && l.AccountId == providerId && l.EntryType == LedgerEntryType.ProviderEarning && l.BookingId != null)
                .Select(l => (Line: l, Booking: market.Bookings.First(b => b.Id == l.BookingId)))
                .OrderByDescending(x => x.Line.CreatedAt)
                .Select(x => new CamCare.Application.Features.Marketplace.EarningLine(x.Booking.Id, x.Booking.Code, x.Booking.Status,
                    x.Booking.Total ?? x.Line.Amount + (x.Booking.CommissionAmount ?? 0m), x.Booking.CommissionAmount ?? 0m, x.Line.Amount, x.Line.Currency, x.Line.CreatedAt))
                .ToList());
    }
}
