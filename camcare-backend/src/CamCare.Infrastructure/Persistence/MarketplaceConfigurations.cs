using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using CamCare.Domain.Catalog;
using CamCare.Domain.Quotations;
using CamCare.Domain.Scheduling;

namespace CamCare.Infrastructure.Persistence;

internal sealed class CategoryConfiguration : IEntityTypeConfiguration<Category>
{
    public void Configure(EntityTypeBuilder<Category> builder)
    {
        builder.ToTable("categories");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.ParentId).HasColumnName("parent_id");
        builder.Property(x => x.NameEn).HasColumnName("name_en").HasMaxLength(100);
        builder.Property(x => x.NameKm).HasColumnName("name_km").HasMaxLength(100);
        builder.Property(x => x.IconKey).HasColumnName("icon_key").HasMaxLength(60);
        builder.Property(x => x.DefaultBookingType).HasColumnName("default_booking_type");
        builder.Property(x => x.CommissionOverride).HasColumnName("commission_override").HasColumnType("numeric(5,2)");
        builder.Property(x => x.IsActive).HasColumnName("is_active");
        builder.Property(x => x.SortOrder).HasColumnName("sort_order");

        builder.HasMany(x => x.DocumentRules).WithOne().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(x => x.DocumentRules).HasField("_documentRules").UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class CategoryDocumentRuleConfiguration : IEntityTypeConfiguration<CategoryDocumentRule>
{
    public void Configure(EntityTypeBuilder<CategoryDocumentRule> builder)
    {
        builder.ToTable("category_document_rules");
        builder.HasKey(x => new { x.CategoryId, x.DocType });
        builder.Property(x => x.CategoryId).HasColumnName("category_id");
        builder.Property(x => x.DocType).HasColumnName("doc_type").HasMaxLength(30);
        builder.Property(x => x.IsRequired).HasColumnName("is_required");
    }
}

internal sealed class ProviderServiceConfiguration : IEntityTypeConfiguration<ProviderService>
{
    public void Configure(EntityTypeBuilder<ProviderService> builder)
    {
        builder.ToTable("services");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.ProviderId).HasColumnName("provider_id");
        builder.Property(x => x.CategoryId).HasColumnName("category_id");
        builder.Property(x => x.TitleEn).HasColumnName("title_en").HasMaxLength(150);
        builder.Property(x => x.TitleKm).HasColumnName("title_km").HasMaxLength(150);
        builder.Property(x => x.Description).HasColumnName("description");
        builder.Property(x => x.BookingType).HasColumnName("booking_type");
        builder.Property(x => x.PriceModel).HasColumnName("price_model");
        builder.Property(x => x.BasePrice).HasColumnName("base_price").HasColumnType("numeric(12,2)");
        builder.Property(x => x.Currency).HasColumnName("currency").HasColumnType("char(3)");
        builder.Property(x => x.DurationMinutes).HasColumnName("duration_minutes");
        builder.Property(x => x.IsActive).HasColumnName("is_active");
        builder.Ignore(x => x.SlotLength);
    }
}

internal sealed class WorkingHoursConfiguration : IEntityTypeConfiguration<WorkingHours>
{
    public void Configure(EntityTypeBuilder<WorkingHours> builder)
    {
        builder.ToTable("working_hours");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.ProviderId).HasColumnName("provider_id");

        // Stored as 0 (Sunday) to 6 (Saturday), the same numbering as .NET DayOfWeek.
        builder.Property(x => x.Weekday).HasColumnName("weekday").HasColumnType("smallint").HasConversion<short>();
        builder.Property(x => x.StartTime).HasColumnName("start_time");
        builder.Property(x => x.EndTime).HasColumnName("end_time");
    }
}

internal sealed class TimeOffConfiguration : IEntityTypeConfiguration<TimeOff>
{
    public void Configure(EntityTypeBuilder<TimeOff> builder)
    {
        builder.ToTable("time_off");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.ProviderId).HasColumnName("provider_id");
        builder.Property(x => x.StartsAt).HasColumnName("starts_at");
        builder.Property(x => x.EndsAt).HasColumnName("ends_at");
        builder.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(200);
        builder.Ignore(x => x.Range);
    }
}

internal sealed class WorkAreaConfiguration : IEntityTypeConfiguration<WorkArea>
{
    public void Configure(EntityTypeBuilder<WorkArea> builder)
    {
        builder.ToTable("provider_work_areas");
        builder.HasKey(x => x.ProviderId);
        builder.Property(x => x.ProviderId).HasColumnName("provider_id").ValueGeneratedNever();
        builder.Property(x => x.Latitude).HasColumnName("latitude").HasColumnType("numeric(9,6)");
        builder.Property(x => x.Longitude).HasColumnName("longitude").HasColumnType("numeric(9,6)");
        builder.Property(x => x.RadiusKm).HasColumnName("radius_km");
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        builder.Ignore(x => x.Base);
    }
}

internal sealed class ServiceAreaConfiguration : IEntityTypeConfiguration<ServiceArea>
{
    public void Configure(EntityTypeBuilder<ServiceArea> builder)
    {
        builder.ToTable("service_areas");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.ProviderId).HasColumnName("provider_id");
        builder.Property(x => x.District).HasColumnName("district").HasMaxLength(60);

        // Declared so EF deletes a removed district before it inserts the same district again in one save.
        builder.HasIndex(x => new { x.ProviderId, x.District }).IsUnique();
    }
}

internal sealed class QuotationConfiguration : IEntityTypeConfiguration<Quotation>
{
    public void Configure(EntityTypeBuilder<Quotation> builder)
    {
        builder.ToTable("quotations");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.BookingId).HasColumnName("booking_id");
        builder.Property(x => x.Status).HasColumnName("status");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at");
        builder.Ignore(x => x.Latest);

        builder.HasMany(x => x.Versions).WithOne().HasForeignKey("QuotationId");
        builder.Navigation(x => x.Versions).HasField("_versions").UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class QuotationVersionConfiguration : IEntityTypeConfiguration<QuotationVersion>
{
    public void Configure(EntityTypeBuilder<QuotationVersion> builder)
    {
        builder.ToTable("quotation_versions");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property<Guid>("QuotationId").HasColumnName("quotation_id");
        builder.Property(x => x.VersionNo).HasColumnName("version_no");
        builder.Property(x => x.Status).HasColumnName("status");
        builder.Property(x => x.TotalAmount).HasColumnName("total").HasColumnType("numeric(12,2)");
        builder.Property(x => x.Currency).HasColumnName("currency").HasColumnType("char(3)");
        builder.Property(x => x.ValidUntil).HasColumnName("valid_until");
        builder.Property(x => x.Note).HasColumnName("note");
        builder.Property(x => x.SupersedesId).HasColumnName("supersedes_id");
        builder.Property(x => x.ProposedStart).HasColumnName("proposed_start");
        builder.Property(x => x.ProposedEnd).HasColumnName("proposed_end");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at");
        builder.Ignore(x => x.Total);
        builder.Ignore(x => x.ProposedSlot);

        builder.HasMany(x => x.Lines).WithOne().HasForeignKey("VersionId");
        builder.Navigation(x => x.Lines).HasField("_lines").UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class QuotationLineConfiguration : IEntityTypeConfiguration<QuotationLine>
{
    public void Configure(EntityTypeBuilder<QuotationLine> builder)
    {
        builder.ToTable("quotation_line_items");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property<Guid>("VersionId").HasColumnName("version_id");
        builder.Property(x => x.Kind).HasColumnName("kind");
        builder.Property(x => x.Description).HasColumnName("description").HasMaxLength(200);
        builder.Property(x => x.Quantity).HasColumnName("quantity").HasColumnType("numeric(8,2)");
        builder.Property(x => x.UnitPriceAmount).HasColumnName("unit_price").HasColumnType("numeric(12,2)");
        builder.Property(x => x.AmountValue).HasColumnName("amount").HasColumnType("numeric(12,2)");
        builder.Property(x => x.Currency).HasColumnName("currency").HasColumnType("char(3)");
        builder.Ignore(x => x.UnitPrice);
        builder.Ignore(x => x.Amount);
    }
}
