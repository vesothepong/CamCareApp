using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using CamCare.Domain;
using CamCare.Domain.Auth;
using CamCare.Domain.Providers;

namespace CamCare.Infrastructure.Persistence;

internal sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.ToTable("users");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.Phone).HasColumnName("phone").HasMaxLength(20);
        builder.Property(x => x.Email).HasColumnName("email").HasMaxLength(255);
        builder.Property(x => x.PasswordHash).HasColumnName("password_hash").HasMaxLength(255);
        builder.Property(x => x.DisplayName).HasColumnName("display_name").HasMaxLength(100);
        builder.Property(x => x.Language).HasColumnName("language").HasColumnType("char(2)");
        builder.Property(x => x.Status).HasColumnName("status").HasMaxLength(20)
            .HasConversion(v => v.ToString().ToLowerInvariant(), v => Enum.Parse<UserStatus>(v, true));
        builder.Property(x => x.PhoneVerifiedAt).HasColumnName("phone_verified_at");
        builder.Property(x => x.FailedLoginCount).HasColumnName("failed_login_count").HasColumnType("smallint");
        builder.Property(x => x.LockedUntil).HasColumnName("locked_until");
        builder.Property(x => x.TotpSecretProtected).HasColumnName("totp_secret_protected").HasMaxLength(512);
        builder.Property(x => x.TotpEnabledAt).HasColumnName("totp_enabled_at");
        builder.Property(x => x.TotpLastStep).HasColumnName("totp_last_step");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at");
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at");

        builder.HasMany(x => x.RoleLinks).WithOne().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(x => x.RoleLinks).HasField("_roles").UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.Ignore(x => x.Roles);
    }
}

internal sealed class UserRoleLinkConfiguration : IEntityTypeConfiguration<UserRoleLink>
{
    public void Configure(EntityTypeBuilder<UserRoleLink> builder)
    {
        builder.ToTable("user_roles");
        builder.HasKey(x => new { x.UserId, x.Role });
        builder.Property(x => x.UserId).HasColumnName("user_id");
        builder.Property(x => x.Role).HasColumnName("role");
    }
}

internal sealed class OtpChallengeConfiguration : IEntityTypeConfiguration<OtpChallenge>
{
    public void Configure(EntityTypeBuilder<OtpChallenge> builder)
    {
        builder.ToTable("otp_challenges");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.Phone).HasColumnName("phone").HasMaxLength(20);
        builder.Property(x => x.CodeHash).HasColumnName("code_hash").HasMaxLength(128);
        builder.Property(x => x.ExpiresAt).HasColumnName("expires_at");
        builder.Property(x => x.Attempts).HasColumnName("attempts").HasColumnType("smallint");
        builder.Property(x => x.ConsumedAt).HasColumnName("consumed_at");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at");
    }
}

internal sealed class RefreshTokenConfiguration : IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<RefreshToken> builder)
    {
        builder.ToTable("refresh_tokens");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.UserId).HasColumnName("user_id");
        builder.Property(x => x.TokenHash).HasColumnName("token_hash").HasMaxLength(128);
        builder.Property(x => x.FamilyId).HasColumnName("family_id");
        builder.Property(x => x.Amr).HasColumnName("amr").HasMaxLength(60);
        builder.Property(x => x.ExpiresAt).HasColumnName("expires_at");
        builder.Property(x => x.ReplacedBy).HasColumnName("replaced_by");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at");

        // If two requests refresh the same token at the same moment, only the first update (revoked_at IS NULL) succeeds.
        builder.Property(x => x.RevokedAt).HasColumnName("revoked_at").IsConcurrencyToken();

        // Tells EF that user_id points at users(id), so a new user is saved before their first session.
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class AuditRowConfiguration : IEntityTypeConfiguration<AuditRow>
{
    public void Configure(EntityTypeBuilder<AuditRow> builder)
    {
        builder.ToTable("audit_logs");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.ActorId).HasColumnName("actor_id");
        builder.Property(x => x.Action).HasColumnName("action").HasMaxLength(80);
        builder.Property(x => x.EntityType).HasColumnName("entity_type").HasMaxLength(60);
        builder.Property(x => x.EntityId).HasColumnName("entity_id");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at");

        // No navigation property either way, but EF still needs to know actor_id points at
        // users(id): without this, when a brand-new user signs up and the same SaveChanges
        // call also writes their audit-log row, EF can send the audit_logs insert before the
        // users insert, and Postgres rejects it (actor_id has no matching user yet).
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.NoAction);
    }
}

internal sealed class ProviderApplicationConfiguration : IEntityTypeConfiguration<ProviderApplication>
{
    public void Configure(EntityTypeBuilder<ProviderApplication> builder)
    {
        builder.ToTable("provider_profiles");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("user_id");
        builder.Property(x => x.BusinessName).HasColumnName("business_name").HasMaxLength(150);
        builder.Property(x => x.Type).HasColumnName("provider_type");
        builder.Property(x => x.Bio).HasColumnName("bio");
        builder.Property(x => x.Status).HasColumnName("status");
        builder.Property(x => x.VerifiedAt).HasColumnName("verified_at");
        builder.Property(x => x.InstantBooking).HasColumnName("instant_booking");
        builder.Property(x => x.PausedAt).HasColumnName("paused_at").ReadOnlyColumn();
        builder.Ignore(x => x.IsListed);

        // Kept up to date by the database from reviews and response times. The application reads them and never writes them.
        builder.Property(x => x.RatingAvg).HasColumnName("rating_avg").HasColumnType("numeric(3,2)").ReadOnlyColumn();
        builder.Property(x => x.RatingCount).HasColumnName("rating_count").ReadOnlyColumn();
        builder.Property(x => x.AvgResponseMinutes).HasColumnName("avg_response_minutes").ReadOnlyColumn();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at");

        // An applicant's correction and an admin's decision can happen at the same moment: the second one to save is refused
        // (409), so nobody approves details they have not read.
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at").IsConcurrencyToken();

        builder.HasMany(x => x.Documents).WithOne().HasForeignKey(x => x.ProviderId);
        builder.Navigation(x => x.Documents).HasField("_documents").UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasMany(x => x.Verifications).WithOne().HasForeignKey(x => x.ProviderId);
        builder.Navigation(x => x.Verifications).HasField("_verifications").UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasMany(x => x.Categories).WithOne().HasForeignKey(x => x.ProviderId);
        builder.Navigation(x => x.Categories).HasField("_categories").UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class ProviderDocumentConfiguration : IEntityTypeConfiguration<ProviderDocument>
{
    public void Configure(EntityTypeBuilder<ProviderDocument> builder)
    {
        builder.ToTable("provider_documents");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.ProviderId).HasColumnName("provider_id");
        builder.Property(x => x.DocType).HasColumnName("doc_type").HasMaxLength(30);
        builder.Property(x => x.FileKey).HasColumnName("file_key").HasMaxLength(255);
        builder.Property(x => x.Status).HasColumnName("status");
        builder.Property(x => x.ReviewedBy).HasColumnName("reviewed_by");
        builder.Property(x => x.RejectReason).HasColumnName("reject_reason");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at");
    }
}

internal sealed class ProviderVerificationConfiguration : IEntityTypeConfiguration<ProviderVerification>
{
    public void Configure(EntityTypeBuilder<ProviderVerification> builder)
    {
        builder.ToTable("provider_verifications");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.ProviderId).HasColumnName("provider_id");
        builder.Property(x => x.Status).HasColumnName("status");
        builder.Property(x => x.DecidedBy).HasColumnName("decided_by");
        builder.Property(x => x.DecisionNote).HasColumnName("decision_note");
        builder.Property(x => x.SubmittedAt).HasColumnName("submitted_at");
        builder.Property(x => x.DecidedAt).HasColumnName("decided_at");
    }
}

internal sealed class ProviderCategoryLinkConfiguration : IEntityTypeConfiguration<ProviderCategoryLink>
{
    public void Configure(EntityTypeBuilder<ProviderCategoryLink> builder)
    {
        builder.ToTable("provider_categories");
        builder.HasKey(x => new { x.ProviderId, x.CategoryId });
        builder.Property(x => x.ProviderId).HasColumnName("provider_id");
        builder.Property(x => x.CategoryId).HasColumnName("category_id");
        builder.Property(x => x.Status).HasColumnName("status");
    }
}
