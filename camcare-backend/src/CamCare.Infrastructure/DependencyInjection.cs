using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using CamCare.Application.Abstractions;
using CamCare.Application.Auth;
using CamCare.Application.Features.Alerts;
using CamCare.Application.Features.Auth;
using CamCare.Application.Features.Bookings;
using CamCare.Application.Features.Marketplace;
using CamCare.Application.Features.Reviews;
using CamCare.Application.Payments;
using CamCare.Domain;
using CamCare.Infrastructure.Alerts;
using CamCare.Infrastructure.Auth;
using CamCare.Infrastructure.Jobs;
using CamCare.Infrastructure.Payments;
using CamCare.Infrastructure.Persistence;
using CamCare.Infrastructure.Security;
using CamCare.Infrastructure.Storage;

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
        services.AddScoped<IExtraWorkRepository, ExtraWorkRepository>();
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
        services.AddScoped<IEarningsSource, EarningsSource>();
        services.AddScoped<CamCare.Application.Features.MoneySafety.IMoneyStore, MoneyStore>();
        services.AddScoped<IReviewStore, ReviewStore>();
        services.AddScoped<CamCare.Application.Features.Trust.ITrustStore, TrustStore>();
        services.AddScoped<CamCare.Application.Features.Trust.IProviderCheckStore, ProviderCheckStore>();
        services.AddScoped<IPasswordResetStore, PasswordResetStore>();
        services.AddScoped<CamCare.Application.Features.Admin.IAdminQueries, AdminQueries>();
        services.AddScoped<IBookingLabelSource, BookingLabelSource>();
        services.AddScoped<IAttachmentRepository, AttachmentRepository>();
        services.AddScoped<INotificationStore, NotificationStore>();
        services.AddSingleton<IAlertProblems, LoggedAlertProblems>();

        // ----- Step 3: deleting accounts, settings, exports, and where to get help -----
        services.AddScoped<CamCare.Application.Features.Accounts.IAccountDeletionStore, AccountDeletionStore>();
        services.AddScoped<CamCare.Application.Features.Admin.ISettingsStore, SettingsStore>();
        services.AddScoped<CamCare.Application.Features.Admin.IExportQueries, ExportQueries>();

        // SUPPORT_TELEGRAM (a username such as CamCareSupport) and SUPPORT_EMAIL in .env. Both optional; never a personal phone.
        services.AddSingleton(CamCare.Application.Features.Admin.SupportSettings.From(
            configuration["Support:Telegram"], configuration["Support:Email"], configuration["Support:Hours"]));

        // ----- Telegram alerts -----
        // Optional. With a bot from @BotFather (TELEGRAM_BOT_TOKEN and TELEGRAM_BOT_USERNAME), people can link Telegram and
        // get their alerts there. Without it, alerts stay in the app's bell.
        var telegram = new TelegramSettings(configuration["Telegram:BotToken"]?.Trim(), configuration["Telegram:BotUsername"]?.Trim().TrimStart('@'));
        services.AddSingleton(telegram);
        if (telegram.Enabled)
        {
            if (!TelegramBotApi.LooksLikeToken(telegram.BotToken!))
            {
                throw new InvalidOperationException("TELEGRAM_BOT_TOKEN does not look like a bot token from @BotFather (digits, a colon, then letters). Check .env.");
            }

            services.AddSingleton<ITelegramApi>(new TelegramBotApi(telegram.BotToken!));
            if (configuration.GetValue("Jobs:Telegram", true))
            {
                services.AddHostedService<TelegramUpdatesWorker>();
                services.AddHostedService<TelegramDeliveryWorker>();
            }
        }
        else
        {
            services.AddSingleton<ITelegramApi, NoTelegramApi>();
        }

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
            var dailyLimit = int.TryParse(configuration["Payments:Bakong:DailyLimit"], out var limit) && limit > 0 ? limit : PacedKhqrGateway.DefaultDailyLimit;
            services.AddSingleton<IKhqrGateway>(sp =>
            {
                var logger = sp.GetRequiredService<ILoggerFactory>().CreateLogger("CamCare.Payments.Bakong");
                return new PacedKhqrGateway(new BakongKhqrGateway(bakongHttp, bakongToken), sp.GetRequiredService<IClock>(), dailyLimit, reason => BakongLog.Paused(logger, reason));
            });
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

        // Phone codes are only for development tools now (the routes are not mapped elsewhere).
        if (environment.IsDevelopment())
        {
            services.AddSingleton<IOtpSender, LogOtpSender>();
        }
        else if (!services.Any(d => d.ServiceType == typeof(IOtpSender)))
        {
            services.AddSingleton<IOtpSender, DisabledOtpSender>();
        }

        // Password-reset codes go by email: SMTP when Email:SmtpHost and Email:From are set (Gmail now, Brevo later), else the log.
        var email = configuration.GetSection("Email").Get<EmailOptions>() ?? new EmailOptions();
        if (email.IsConfigured)
        {
            services.AddSingleton(email);
            services.AddSingleton<IEmailSender, SmtpEmailSender>();
        }
        else if (environment.IsDevelopment())
        {
            services.AddSingleton<IEmailSender, LogEmailSender>();
        }
        else
        {
            throw new InvalidOperationException("No email sender is configured. Set Email:SmtpHost, Email:From, Email:Username and Email:Password.");
        }

        services.AddHostedService<DatabaseVersionCheck>();
        services.AddHostedService<AdminSeeder>();

        // Time limits on bookings. Set Jobs:BookingTimeouts to false on extra servers if you want only one to run it.
        if (configuration.GetValue("Jobs:BookingTimeouts", true))
        {
            services.AddHostedService<BookingTimeoutWorker>();
        }

        // ----- File storage (chat photos) -----
        // With R2 (or any S3-compatible) settings, files go to that private bucket. Without them, Development keeps files
        // in a capped local folder, and any other environment refuses to start.
        var s3 = configuration.GetSection("Storage:S3");
        if (!string.IsNullOrWhiteSpace(s3["Endpoint"]))
        {
            var settings = new S3Settings(
                new Uri(s3["Endpoint"]!),
                Require(s3["Bucket"], "Storage:S3:Bucket (R2_BUCKET)"),
                Require(s3["AccessKeyId"], "Storage:S3:AccessKeyId (R2_ACCESS_KEY_ID)"),
                Require(s3["SecretAccessKey"], "Storage:S3:SecretAccessKey (R2_SECRET_ACCESS_KEY)"),
                s3["Region"] is { Length: > 0 } region ? region : "auto");
            services.AddSingleton<IFileStorage>(new S3CompatibleStorage(new HttpClient { Timeout = TimeSpan.FromSeconds(30) }, settings, () => DateTimeOffset.UtcNow));
        }
        else if (environment.IsDevelopment())
        {
            var local = configuration.GetSection("Storage:Local");
            var root = local["Path"] is { Length: > 0 } path ? path : Path.Combine(AppContext.BaseDirectory, "files");
            var capMegabytes = local.GetValue("CapMegabytes", 200);
            var publicBase = new Uri((local["PublicBaseUrl"] is { Length: > 0 } url ? url : "http://localhost:8080").TrimEnd('/') + "/");

            // The link-signing key is derived from the OTP key, so it stays the same across restarts without another secret.
            var linkKey = System.Security.Cryptography.HMACSHA256.HashData(Convert.FromBase64String(otpKey!), "camcare-local-files"u8);
            var storage = new LocalFileStorage(root, capMegabytes * 1024L * 1024L, publicBase, linkKey, () => DateTimeOffset.UtcNow);
            services.AddSingleton<IFileStorage>(storage);
            services.AddSingleton<ISignedFileReader>(storage);
        }
        else
        {
            throw new InvalidOperationException("File storage is not configured. Set R2_ENDPOINT, R2_BUCKET, R2_ACCESS_KEY_ID and R2_SECRET_ACCESS_KEY.");
        }

        // Confirms pending KHQR payments every 10 seconds. Set Jobs:PaymentChecks to false on extra servers if you want only one to run it.
        if (configuration.GetValue("Jobs:PaymentChecks", true))
        {
            services.AddHostedService<PaymentCheckWorker>();
        }
        services.AddHealthChecks().AddDbContextCheck<AppDbContext>("database");
        return services;
    }

    private static string Require(string? value, string name) =>
        string.IsNullOrWhiteSpace(value) ? throw new InvalidOperationException($"{name} is not set.") : value;
}
