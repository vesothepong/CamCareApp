using Microsoft.EntityFrameworkCore;
using CamCare.Domain;
using CamCare.Domain.Auth;
using CamCare.Domain.Bookings;
using CamCare.Domain.Catalog;
using CamCare.Domain.Payments;
using CamCare.Domain.Common;
using CamCare.Domain.Messaging;
using CamCare.Domain.Providers;
using CamCare.Domain.Quotations;
using CamCare.Domain.Scheduling;

namespace CamCare.Infrastructure.Persistence;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Booking> Bookings => Set<Booking>();

    public DbSet<User> Users => Set<User>();

    public DbSet<OtpChallenge> OtpChallenges => Set<OtpChallenge>();

    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    public DbSet<ProviderApplication> ProviderApplications => Set<ProviderApplication>();

    public DbSet<ProviderCategoryLink> ProviderCategories => Set<ProviderCategoryLink>();

    public DbSet<Category> Categories => Set<Category>();

    public DbSet<CategoryDocumentRule> CategoryRules => Set<CategoryDocumentRule>();

    public DbSet<ProviderService> Services => Set<ProviderService>();

    public DbSet<WorkingHours> WorkingHours => Set<WorkingHours>();

    public DbSet<TimeOff> TimeOff => Set<TimeOff>();

    public DbSet<WorkArea> WorkAreas => Set<WorkArea>();

    public DbSet<ServiceArea> ServiceAreas => Set<ServiceArea>();

    public DbSet<Quotation> Quotations => Set<Quotation>();

    public DbSet<ExtraWork> ExtraWorks => Set<ExtraWork>();

    public DbSet<Payment> Payments => Set<Payment>();

    public DbSet<Conversation> Conversations => Set<Conversation>();

    public DbSet<Message> Messages => Set<Message>();

    internal DbSet<AuditRow> AuditRows => Set<AuditRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // These must match the enum types created by camcare-schema.sql and mapped in DependencyInjection.
        modelBuilder.HasPostgresEnum<BookingStatus>("booking_status");
        modelBuilder.HasPostgresEnum<BookingType>("booking_type");
        modelBuilder.HasPostgresEnum<ProviderStatus>("provider_status");
        modelBuilder.HasPostgresEnum<ProviderType>("provider_type");
        modelBuilder.HasPostgresEnum<DocStatus>("doc_status");
        modelBuilder.HasPostgresEnum<UserRole>("user_role");
        modelBuilder.HasPostgresEnum<PriceModel>("price_model");
        modelBuilder.HasPostgresEnum<QuotationStatus>("quotation_status");
        modelBuilder.HasPostgresEnum<LineKind>("line_kind");
        modelBuilder.HasPostgresEnum<PaymentStatus>("payment_status");
        modelBuilder.HasPostgresEnum<PaymentMethod>("payment_method");
        modelBuilder.HasPostgresEnum<LedgerAccount>("ledger_account");
        modelBuilder.HasPostgresEnum<LedgerDirection>("ledger_direction");
        modelBuilder.HasPostgresEnum<LedgerEntryType>("ledger_entry_type");
        modelBuilder.HasPostgresEnum<MessageKind>("message_kind");

        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);

        // Every domain object makes its own id (UUID v7) when it is created. Without this, EF would assume a non-empty id
        // means "already saved", and a new child added to a loaded aggregate (a document, a quotation version) would be
        // sent as an UPDATE instead of an INSERT.
        foreach (var entity in modelBuilder.Model.GetEntityTypes().Where(t => typeof(Entity).IsAssignableFrom(t.ClrType)).ToList())
        {
            modelBuilder.Entity(entity.ClrType).Property(nameof(Entity.Id)).ValueGeneratedNever();
        }
    }
}
