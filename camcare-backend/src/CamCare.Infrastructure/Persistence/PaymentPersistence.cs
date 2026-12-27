using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using CamCare.Application.Abstractions;
using CamCare.Domain;
using CamCare.Domain.Bookings;
using CamCare.Domain.Payments;

namespace CamCare.Infrastructure.Persistence;

internal sealed class PaymentConfiguration : IEntityTypeConfiguration<Payment>
{
    public void Configure(EntityTypeBuilder<Payment> builder)
    {
        builder.ToTable("payments");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");

        // Declared so EF writes a booking before its payments, and so the payment column is a real reference in the model.
        builder.Property(x => x.BookingId).HasColumnName("booking_id");
        builder.HasOne<Booking>().WithMany().HasForeignKey(x => x.BookingId).OnDelete(DeleteBehavior.NoAction);

        // Declared so EF writes an extra before its payments.
        builder.Property(x => x.ExtraWorkId).HasColumnName("extra_work_id");
        builder.HasOne<ExtraWork>().WithMany().HasForeignKey(x => x.ExtraWorkId).OnDelete(DeleteBehavior.NoAction);

        builder.Property(x => x.Gateway).HasColumnName("gateway").HasMaxLength(30);
        builder.Property(x => x.GatewayRef).HasColumnName("gateway_ref").HasMaxLength(100);
        builder.Property(x => x.IdempotencyKey).HasColumnName("idempotency_key").HasMaxLength(100);
        builder.Property(x => x.Method).HasColumnName("method");
        builder.Property(x => x.Amount).HasColumnName("amount").HasColumnType("numeric(12,2)");
        builder.Property(x => x.Currency).HasColumnName("currency").HasColumnType("char(3)");
        builder.Property(x => x.Status).HasColumnName("status");
        builder.Property(x => x.PaidAt).HasColumnName("paid_at");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at");
        builder.Property(x => x.QrPayload).HasColumnName("qr_payload");
        builder.Property(x => x.QrMd5).HasColumnName("qr_md5").HasColumnType("char(32)");
        builder.Property(x => x.ExpiresAt).HasColumnName("expires_at");
    }
}

internal sealed class LedgerEntryConfiguration : IEntityTypeConfiguration<LedgerEntry>
{
    public void Configure(EntityTypeBuilder<LedgerEntry> builder)
    {
        builder.ToTable("ledger_entries");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.AccountType).HasColumnName("account_type");
        builder.Property(x => x.AccountId).HasColumnName("account_id");
        builder.Property(x => x.BookingId).HasColumnName("booking_id");
        builder.Property(x => x.PaymentId).HasColumnName("payment_id");
        builder.Property(x => x.EntryType).HasColumnName("entry_type");
        builder.Property(x => x.Direction).HasColumnName("direction");
        builder.Property(x => x.Amount).HasColumnName("amount").HasColumnType("numeric(12,2)");
        builder.Property(x => x.Currency).HasColumnName("currency").HasColumnType("char(3)");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at");

        // Declared so EF writes the booking and payment before their ledger lines.
        builder.HasOne<Booking>().WithMany().HasForeignKey(x => x.BookingId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Payment>().WithMany().HasForeignKey(x => x.PaymentId).OnDelete(DeleteBehavior.NoAction);
    }
}

internal sealed class PaymentEventConfiguration : IEntityTypeConfiguration<PaymentEvent>
{
    public void Configure(EntityTypeBuilder<PaymentEvent> builder)
    {
        builder.ToTable("payment_events");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.PaymentId).HasColumnName("payment_id");
        builder.Property(x => x.GatewayEventId).HasColumnName("gateway_event_id").HasMaxLength(100);
        builder.Property(x => x.Payload).HasColumnName("payload").HasColumnType("jsonb");
        builder.Property(x => x.ReceivedAt).HasColumnName("received_at");
        builder.HasOne<Payment>().WithMany().HasForeignKey(x => x.PaymentId).OnDelete(DeleteBehavior.NoAction);
    }
}

internal sealed class PaymentRepository(AppDbContext db) : IPaymentRepository
{
    public async Task AddAsync(Payment payment, CancellationToken cancellationToken) => await db.Payments.AddAsync(payment, cancellationToken);

    public Task<Payment?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        db.Payments.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);

    public Task<Payment?> FindPendingForBookingAsync(Guid bookingId, CancellationToken cancellationToken) =>
        db.Payments
            .Where(p => p.BookingId == bookingId && p.ExtraWorkId == null && p.Status == PaymentStatus.Pending)
            .OrderByDescending(p => p.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<Payment?> FindPendingForExtraAsync(Guid extraWorkId, CancellationToken cancellationToken) =>
        db.Payments
            .Where(p => p.ExtraWorkId == extraWorkId && p.Status == PaymentStatus.Pending)
            .OrderByDescending(p => p.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<Payment>> ListPendingAsync(int limit, CancellationToken cancellationToken) =>
        await db.Payments
            .Where(p => p.Status == PaymentStatus.Pending)
            .OrderBy(p => p.CreatedAt)
            .Take(limit)
            .ToListAsync(cancellationToken);

    public async Task AddEventAsync(PaymentEvent paymentEvent, CancellationToken cancellationToken) =>
        await db.Set<PaymentEvent>().AddAsync(paymentEvent, cancellationToken);

    public Task AddLedgerEntriesAsync(IEnumerable<LedgerEntry> entries, CancellationToken cancellationToken) =>
        db.Set<LedgerEntry>().AddRangeAsync(entries, cancellationToken);
}
