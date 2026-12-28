using CamCare.Application.Auth;
using CamCare.Application.Features.Alerts;
using CamCare.Application.Features.Auth;
using CamCare.Application.Features.Bookings;
using CamCare.Application.Features.Categories;
using CamCare.Application.Features.Chat;
using CamCare.Application.Features.Marketplace;
using CamCare.Application.Features.Providers;
using CamCare.Application.Features.Reviews;
using CamCare.Application.Payments;

namespace CamCare.Api.Infrastructure;

/// <summary>Registers the use-case handlers. The composition root lives here so the Application project needs no packages.</summary>
public static class ApplicationRegistration
{
    public static IServiceCollection AddApplicationHandlers(this IServiceCollection services)
    {
        services.AddScoped<SessionService>();

        services.AddScoped<ListCategoriesHandler>();
        services.AddScoped<RequestBookingHandler>();
        services.AddScoped<BookingLifecycleHandler>();
        services.AddScoped<ProcessTimeoutsHandler>();
        services.AddScoped<LateJobsHandler>();
        services.AddScoped<CategoryAdminHandler>();
        services.AddScoped<ProviderServicesHandler>();
        services.AddScoped<ScheduleHandler>();
        services.AddScoped<EarningsHandler>();
        services.AddScoped<CamCare.Application.Features.Trust.ProviderMarks>();
        services.AddScoped<CamCare.Application.Features.Trust.ProviderCheckHandler>();
        services.AddScoped<CamCare.Application.Features.MoneySafety.PartsReceipt>();
        services.AddScoped<CamCare.Application.Features.MoneySafety.PartsReceiptHandler>();
        services.AddScoped<CamCare.Application.Features.MoneySafety.JobSettlement>();
        services.AddScoped<CamCare.Application.Features.MoneySafety.BookingMoneyHandler>();
        services.AddScoped<CamCare.Application.Features.MoneySafety.ProblemHandler>();
        services.AddScoped<CamCare.Application.Features.Trust.OutsidePaymentHandler>();
        services.AddScoped<CamCare.Application.Features.MoneySafety.ProviderPayoutHandler>();
        services.AddScoped<CamCare.Application.Features.MoneySafety.AdminMoneyHandler>();
        services.AddScoped<IAlerts, AlertService>();
        services.AddScoped<NotificationInboxHandler>();
        services.AddScoped<TelegramLinkHandler>();
        services.AddScoped<TelegramBotHandler>();
        services.AddScoped<TelegramDeliveryHandler>();
        services.AddScoped<BookingAlternativesHandler>();
        services.AddScoped<AskSeveralHandler>();
        services.AddScoped<ExtraWorkHandler>();
        services.AddScoped<DiscoveryHandler>();
        services.AddScoped<ReviewHandler>();
        services.AddScoped<PaymentHandler>();
        services.AddScoped<PaymentConfirmer>();
        services.AddScoped<CheckPendingPaymentsHandler>();
        services.AddScoped<ChatHandler>();
        services.AddScoped<BookingLabeler>();
        services.AddScoped<MessageViewBuilder>();
        services.AddScoped<BookingChatPoster>();
        services.AddScoped<BookingExtras>();

        services.AddScoped<RequestOtpHandler>();
        services.AddScoped<VerifyOtpHandler>();
        services.AddScoped<PasswordLoginHandler>();
        services.AddScoped<RegisterHandler>();
        services.AddScoped<ForgotPasswordHandler>();
        services.AddScoped<ResetPasswordHandler>();
        services.AddScoped<RefreshHandler>();
        services.AddScoped<LogoutHandler>();
        services.AddScoped<LogoutAllHandler>();
        services.AddScoped<MeHandler>();
        services.AddScoped<UpdateMeHandler>();
        services.AddScoped<BeginTotpEnrollmentHandler>();
        services.AddScoped<ConfirmTotpHandler>();

        services.AddScoped<SubmitProviderApplicationHandler>();
        services.AddScoped<UploadProviderDocumentHandler>();
        services.AddScoped<GetMyApplicationHandler>();
        services.AddScoped<RequiredDocumentsHandler>();
        services.AddScoped<ChangeProviderApplicationHandler>();
        services.AddScoped<DecideProviderApplicationHandler>();
        services.AddScoped<ApplicationReviewHandler>();
        services.AddScoped<UpdateProviderProfileHandler>();
        services.AddScoped<CamCare.Application.Features.Admin.AdminOverviewHandler>();
        services.AddScoped<CamCare.Application.Features.Admin.AdminListsHandler>();
        services.AddScoped<CamCare.Application.Features.Admin.SetUserStatusHandler>();
        services.AddScoped<ListPendingApplicationsHandler>();
        services.AddScoped<ListDecidedApplicationsHandler>();

        // Step 2, trust: photos, reports and review moderation.
        services.AddScoped<CamCare.Application.Features.Trust.ProviderPhotoLinks>();
        services.AddScoped<CamCare.Application.Features.Trust.ProviderPhotoHandler>();
        services.AddScoped<CamCare.Application.Features.Trust.ReportHandler>();
        services.AddScoped<CamCare.Application.Features.Trust.AdminReportHandler>();
        services.AddScoped<CamCare.Application.Features.Trust.AdminReviewHandler>();

        // Step 3: deleting an account, settings and exports.
        services.AddScoped<CamCare.Application.Features.Accounts.AccountDeletionHandler>();
        services.AddScoped<CamCare.Application.Features.Admin.PlatformSettingsHandler>();
        services.AddScoped<CamCare.Application.Features.Admin.ExportHandler>();
        return services;
    }
}
