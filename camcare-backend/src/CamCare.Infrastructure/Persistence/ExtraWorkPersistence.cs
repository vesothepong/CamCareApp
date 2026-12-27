using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using CamCare.Application.Abstractions;
using CamCare.Domain.Bookings;

namespace CamCare.Infrastructure.Persistence;

internal sealed class ExtraWorkConfiguration : IEntityTypeConfiguration<ExtraWork>
{
    public void Configure(EntityTypeBuilder<ExtraWork> builder)
    {
        builder.ToTable("extra_works");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.BookingId).HasColumnName("booking_id");
        builder.Property(x => x.Description).HasColumnName("description").HasMaxLength(ExtraWork.MaxDescription);
        builder.Property(x => x.LaborAmount).HasColumnName("labor_amount").HasColumnType("numeric(12,2)");
        builder.Property(x => x.PartsAmount).HasColumnName("parts_amount").HasColumnType("numeric(12,2)");
        builder.Property(x => x.Currency).HasColumnName("currency").HasColumnType("char(3)");

        // Plain text in the database ('asked'). Also the concurrency check: paying it and taking it back at the same moment
        // cannot both succeed.
        builder.Property(x => x.Status).HasColumnName("status").HasMaxLength(12)
            .HasConversion(v => ToText(v), v => FromText(v)).IsConcurrencyToken();
        builder.Property(x => x.CommissionAmount).HasColumnName("commission_amount").HasColumnType("numeric(12,2)");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at");
        builder.Property(x => x.ClosedAt).HasColumnName("closed_at");
        builder.Ignore(x => x.Amount);
        builder.HasOne<Booking>().WithMany().HasForeignKey(x => x.BookingId).OnDelete(DeleteBehavior.NoAction);
    }

    private static string ToText(ExtraWorkStatus status) => status switch
    {
        ExtraWorkStatus.Asked => "asked",
        ExtraWorkStatus.Paid => "paid",
        ExtraWorkStatus.Declined => "declined",
        _ => "withdrawn",
    };

    private static ExtraWorkStatus FromText(string status) => Enum.Parse<ExtraWorkStatus>(status, ignoreCase: true);
}

internal sealed class ExtraWorkRepository(AppDbContext db) : IExtraWorkRepository
{
    public async Task AddAsync(ExtraWork extra, CancellationToken cancellationToken) => await db.ExtraWorks.AddAsync(extra, cancellationToken);

    public Task<ExtraWork?> FindAsync(Guid id, CancellationToken cancellationToken) => db.ExtraWorks.FirstOrDefaultAsync(e => e.Id == id, cancellationToken);

    public Task<ExtraWork?> FindOpenAsync(Guid bookingId, CancellationToken cancellationToken) =>
        db.ExtraWorks.FirstOrDefaultAsync(e => e.BookingId == bookingId && e.Status == ExtraWorkStatus.Asked, cancellationToken);

    public async Task<IReadOnlyList<ExtraWork>> ListAsync(Guid bookingId, CancellationToken cancellationToken) =>
        await db.ExtraWorks.AsNoTracking().Where(e => e.BookingId == bookingId).OrderBy(e => e.CreatedAt).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<ExtraWork>> FindManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        await db.ExtraWorks.AsNoTracking().Where(e => ids.Contains(e.Id)).ToListAsync(cancellationToken);
}
