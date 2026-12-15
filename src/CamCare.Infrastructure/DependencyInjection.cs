using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Npgsql;
using CamCare.Application.Abstractions;
using CamCare.Application.Auth;
using CamCare.Domain;
using CamCare.Infrastructure.Auth;
using CamCare.Infrastructure.Jobs;
using CamCare.Infrastructure.Payments;
using CamCare.Infrastructure.Persistence;
using CamCare.Infrastructure.Security;

namespace CamCare.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        var connectionString = configuration.GetConnectionString("Default");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException("ConnectionStrings:Default is not set. Set it in the environment or user secrets.");
        }

        // PostgreSQL enum types are mapped once, on the data source, and shared by all connections.
        var dataSourceBuilder = new NpgsqlDataSourceBuilder(connectionString);
        dataSourceBuilder.MapEnum<BookingStatus>("booking_status");
        dataSourceBuilder.MapEnum<BookingType>("booking_type");
        dataSourceBuilder.MapEnum<ProviderStatus>("provider_status");
        dataSourceBuilder.MapEnum<ProviderType>("provider_type");
        dataSourceBuilder.MapEnum<DocStatus>("doc_status");
        dataSourceBuilder.MapEnum<UserRole>("user_role");
        dataSourceBuilder.MapEnum<PriceModel>("price_model");
        dataSourceBuilder.MapEnum<QuotationStatus>("quotation_status");
        dataSourceBuilder.MapEnum<LineKind>("line_kind");
        dataSourceBuilder.MapEnum<PaymentStatus>("payment_status");
        dataSourceBuilder.MapEnum<PaymentMethod>("payment_method");
        dataSourceBuilder.MapEnum<LedgerAccount>("ledger_account");
        dataSourceBuilder.MapEnum<LedgerDirection>("ledger_direction");
        dataSourceBuilder.MapEnum<LedgerEntryType>("ledger_entry_type");
        dataSourceBuilder.MapEnum<MessageKind>("message_kind");
        services.AddSingleton(dataSourceBuilder.Build());

        services.AddScoped<SessionUserInterceptor>();
        // Npgsql's EF Core provider 9 and later also wants each enum registered here, not only on the data source above.
        services.AddDbContext<AppDbContext>((provider, options) => options
            .UseNpgsql(provider.GetRequiredService<NpgsqlDataSource>(), npgsql => npgsql
                .MapEnum<BookingStatus>("booking_status")
                .MapEnum<BookingType>("booking_type")
                .MapEnum<ProviderStatus>("provider_status")
                .MapEnum<ProviderType>("provider_type")
                .MapEnum<DocStatus>("doc_status")
                .MapEnum<UserRole>("user_role")
                .MapEnum<PriceModel>("price_model")
                .MapEnum<QuotationStatus>("quotation_status")
                .MapEnum<LineKind>("line_kind")
                .MapEnum<PaymentStatus>("payment_status")
                .MapEnum<PaymentMethod>("payment_method")
                .MapEnum<LedgerAccount>("ledger_account")
                .MapEnum<LedgerDirection>("ledger_direction")
                .MapEnum<LedgerEntryType>("ledger_entry_type")
                .MapEnum<MessageKind>("message_kind"))
            .AddInterceptors(provider.GetRequiredService<SessionUserInterceptor>()));

        services.AddScoped<IBookingRepository, BookingRepository>();
        services.AddScoped<ICatalogReadStore, CatalogReadStore>();
        services.AddScoped<IProviderDirectory, ProviderDirectory>();
        services.AddScoped<ICatalogRepository, CatalogRepository>();
        services.AddScoped<IScheduleRepository, ScheduleRepository>();
        services.AddScoped<IQuotationRepository, QuotationRepository>();
        services.AddScoped<ICommissionRates, CommissionRates>();
        services.AddScoped<IProviderSearch, ProviderSearch>();
        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IOtpRepository, OtpRepository>();
        services.AddScoped<IRefreshTokenRepository, RefreshTokenRepository>();
        services.AddScoped<IProviderApplicationRepository, ProviderApplicationRepository>();
        services.AddScoped<IAuditLog, AuditLog>();
        services.AddScoped<IPaymentRepository, PaymentRepository>();
        services.AddScoped<IChatRepository, ChatRepository>();

        // ----- Payments (KHQR) -----
        // The merchant details printed into every code. Development uses a placeholder account, since nothing real is paid there.
        var khqr = configuration.GetSection("Payments:Khqr");
        var accountId = khqr["BakongAccountId"];
        if (string.IsNullOrWhiteSpace(accountId))
        {
            accountId = environment.IsDevelopment()
                ? "camcare@devb"
                : throw new InvalidOperationException("Payments:Khqr:BakongAccountId is not set. Set BAKONG_ACCOUNT_ID (for example yourname@aclb) in the environment.");
        }

        services.AddSingleton(new KhqrMerchant(
            accountId,
            khqr["MerchantName"] is { Length: > 0 } name ? name : "CamCare",
            khqr["MerchantCity"] is { Length: > 0 } city ? city : "Phnom Penh"));

        // With a Bakong token, payments are checked with the real Bakong API. Without one, Development uses the simulator
        // (nothing real is paid; see the dev-only "simulate paid" route) and any other environment refuses to start.
        var bakongToken = configuration["Payments:Bakong:Token"];
        if (!string.IsNullOrWhiteSpace(bakongToken))
        {
            var baseUrl = configuration["Payments:Bakong:BaseUrl"] is { Length: > 0 } url ? url : BakongKhqrGateway.DefaultBaseUrl;
            var bakongHttp = new HttpClient { BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/"), Timeout = TimeSpan.FromSeconds(10) };
            services.AddSingleton<IKhqrGateway>(new BakongKhqrGateway(bakongHttp, bakongToken));
        }
        else if (environment.IsDevelopment())
        {
            services.AddSingleton<SimulatedKhqrGateway>();
            services.AddSingleton<IKhqrGateway>(sp => sp.GetRequiredService<SimulatedKhqrGateway>());
            services.AddSingleton<IPaymentSimulator>(sp => sp.GetRequiredService<SimulatedKhqrGateway>());
        }
        else
        {
            throw new InvalidOperationException("Payments:Bakong:Token is not set. Set BAKONG_TOKEN (from the Bakong developer portal) in the environment.");
        }

        // ----- Security -----
        services.AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(JwtOptions.Section))
            .ValidateDataAnnotations()
            .Validate(o => JwtOptions.IsStrongKey(o.SigningKey), "Auth:Jwt:SigningKey must be Base64 text of at least 32 bytes.")
            .ValidateOnStart();

        var otpKey = configuration["Auth:OtpHmacKey"];
        if (!JwtOptions.IsStrongKey(otpKey))
        {
            throw new InvalidOperationException("Auth:OtpHmacKey must be Base64 text of at least 32 bytes. Create one with: openssl rand -base64 48");
        }

        services.AddSingleton<ISecretHasher>(new SecretHasher(Convert.FromBase64String(otpKey!)));
        services.AddSingleton<IPasswordHasher, Pbkdf2PasswordHasher>();
        services.AddSingleton<ISecureRandom, SecureRandom>();
        services.AddSingleton<IAccessTokenIssuer, JwtAccessTokenIssuer>();
        services.AddSingleton(provider =>
        {
            var jwt = provider.GetRequiredService<IOptions<JwtOptions>>().Value;
            return new AuthSettings(TimeSpan.FromMinutes(jwt.AccessTokenMinutes), TimeSpan.FromDays(jwt.RefreshTokenDays));
        });

        // Authenticator secrets are encrypted with keys stored on disk, outside the database. Keep that folder safe and backed up.
        var keysPath = configuration["DataProtection:KeysPath"] ?? Path.Combine(AppContext.BaseDirectory, "keys");
        services.AddDataProtection().SetApplicationName("CamCare").PersistKeysToFileSystem(new DirectoryInfo(keysPath));
        services.AddSingleton<ITotpSecretProtector, TotpSecretProtector>();

        if (environment.IsDevelopment())
        {
            services.AddSingleton<IOtpSender, LogOtpSender>();
        }
        else if (!services.Any(d => d.ServiceType == typeof(IOtpSender)))
        {
            throw new InvalidOperationException("No SMS sender is configured. Register an IOtpSender for your SMS provider before running outside Development.");
        }

        services.AddHostedService<DatabaseVersionCheck>();
        services.AddHostedService<AdminSeeder>();

        // Time limits on bookings. Set Jobs:BookingTimeouts to false on extra servers if you want only one to run it.
        if (configuration.GetValue("Jobs:BookingTimeouts", true))
        {
            services.AddHostedService<BookingTimeoutWorker>();
        }

        // Confirms pending KHQR payments every 10 seconds. Set Jobs:PaymentChecks to false on extra servers if you want only one to run it.
        if (configuration.GetValue("Jobs:PaymentChecks", true))
        {
            services.AddHostedService<PaymentCheckWorker>();
        }
        services.AddHealthChecks().AddDbContextCheck<AppDbContext>("database");
        return services;
    }
}
