using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using CamCare.Domain.Bookings;

namespace CamCare.Infrastructure.Persistence;

internal static class PropertyBuilderExtensions
{
    /// <summary>A column the database fills in (defaults or triggers). EF reads it but never sends it in an insert or update.</summary>
    public static PropertyBuilder<T> ReadOnlyColumn<T>(this PropertyBuilder<T> property)
    {
        property.ValueGeneratedOnAddOrUpdate();
        property.Metadata.SetBeforeSaveBehavior(PropertySaveBehavior.Ignore);
        property.Metadata.SetAfterSaveBehavior(PropertySaveBehavior.Ignore);
        return property;
    }
}

internal sealed class BookingConfiguration : IEntityTypeConfiguration<Booking>
{
    public void Configure(EntityTypeBuilder<Booking> builder)
    {
        builder.ToTable("bookings");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");

        // The code is produced by the database sequence (CC-1000 and up) and read back after the insert.
        builder.Property(x => x.Code).HasColumnName("code").HasMaxLength(12)
            .HasDefaultValueSql("'CC-' || nextval('booking_code_seq')::text").ValueGeneratedOnAdd();

        builder.Property(x => x.CustomerId).HasColumnName("customer_id");
        builder.Property(x => x.ProviderId).HasColumnName("provider_id");
        builder.Property(x => x.ServiceId).HasColumnName("service_id");
        builder.Property(x => x.AddressId).HasColumnName("address_id");
        builder.Property(x => x.AddressLine).HasColumnName("address_line").HasMaxLength(255);
        builder.Property(x => x.AddressDistrict).HasColumnName("address_district").HasMaxLength(60);
        builder.Property(x => x.Latitude).HasColumnName("latitude").HasColumnType("numeric(9,6)");
        builder.Property(x => x.Longitude).HasColumnName("longitude").HasColumnType("numeric(9,6)");
        builder.Property(x => x.BookingType).HasColumnName("booking_type");
        builder.Property(x => x.Status).HasColumnName("status");
        builder.Property(x => x.ProblemDescription).HasColumnName("problem_description");
        builder.Property(x => x.ScheduledStart).HasColumnName("scheduled_start");
        builder.Property(x => x.ScheduledEnd).HasColumnName("scheduled_end");
        builder.Property(x => x.AcceptedVersionId).HasColumnName("accepted_version_id");
        builder.Property(x => x.Subtotal).HasColumnName("subtotal").HasColumnType("numeric(12,2)");
        builder.Property(x => x.CommissionRate).HasColumnName("commission_rate").HasColumnType("numeric(5,2)");
        builder.Property(x => x.CommissionAmount).HasColumnName("commission_amount").HasColumnType("numeric(12,2)");
        builder.Property(x => x.Total).HasColumnName("total").HasColumnType("numeric(12,2)");
        builder.Property(x => x.Currency).HasColumnName("currency").HasColumnType("char(3)");
        builder.Property(x => x.CancelReason).HasColumnName("cancel_reason");
        builder.Property(x => x.CancelledById).HasColumnName("cancelled_by");
        builder.Property(x => x.ProposedVisitStart).HasColumnName("proposed_visit_start");
        builder.Property(x => x.ProposedVisitEnd).HasColumnName("proposed_visit_end");
        builder.Property(x => x.ProposedVisitReason).HasColumnName("proposed_visit_reason");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at");
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at");

        // The application sets it for its own time limits; the database trigger also stamps it whenever the status changes.
        builder.Property(x => x.StatusChangedAt).HasColumnName("status_changed_at");

        // A database trigger raises this number on every update, so two people changing one booking at once are detected.
        builder.Property(x => x.RowVersion).HasColumnName("row_version").IsConcurrencyToken().ValueGeneratedOnAddOrUpdate();

        builder.Ignore(x => x.Slot);
    }
}
