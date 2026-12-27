using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using CamCare.Application.Abstractions;
using CamCare.Domain;
using CamCare.Domain.Auth;
using CamCare.Domain.Bookings;
using CamCare.Domain.Messaging;
using CamCare.Domain.Quotations;

namespace CamCare.Infrastructure.Persistence;

internal sealed class ConversationConfiguration : IEntityTypeConfiguration<Conversation>
{
    public void Configure(EntityTypeBuilder<Conversation> builder)
    {
        builder.ToTable("conversations");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.CustomerId).HasColumnName("customer_id");
        builder.Property(x => x.ProviderId).HasColumnName("provider_id");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at");
    }
}

internal sealed class MessageConfiguration : IEntityTypeConfiguration<Message>
{
    public void Configure(EntityTypeBuilder<Message> builder)
    {
        builder.ToTable("messages");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.ConversationId).HasColumnName("conversation_id");
        builder.Property(x => x.SenderId).HasColumnName("sender_id");
        builder.Property(x => x.Kind).HasColumnName("kind");
        builder.Property(x => x.Body).HasColumnName("body");
        builder.Property(x => x.AttachmentId).HasColumnName("attachment_id");
        builder.Property(x => x.QuotationVersionId).HasColumnName("quotation_version_id");
        builder.Property(x => x.BookingId).HasColumnName("booking_id");
        builder.Property(x => x.ExtraWorkId).HasColumnName("extra_work_id");
        builder.Property(x => x.SentAt).HasColumnName("sent_at");
        builder.Property(x => x.ReadAt).HasColumnName("read_at");

        // Declared so EF always writes a new conversation before its first message.
        builder.HasOne<Conversation>().WithMany().HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.SenderId).OnDelete(DeleteBehavior.NoAction);

        // Declared so EF writes a photo's attachment row before the message that points to it.
        builder.HasOne<Attachment>().WithMany().HasForeignKey(x => x.AttachmentId).OnDelete(DeleteBehavior.NoAction);

        // Declared so EF writes a new quotation version before the card that points to it.
        builder.HasOne<QuotationVersion>().WithMany().HasForeignKey(x => x.QuotationVersionId).OnDelete(DeleteBehavior.NoAction);

        // Declared so EF writes a new booking before the card of its price request.
        builder.HasOne<Booking>().WithMany().HasForeignKey(x => x.BookingId).OnDelete(DeleteBehavior.NoAction);

        // Declared so EF writes new extra work before its card.
        builder.HasOne<ExtraWork>().WithMany().HasForeignKey(x => x.ExtraWorkId).OnDelete(DeleteBehavior.NoAction);
    }
}

internal sealed class AttachmentConfiguration : IEntityTypeConfiguration<Attachment>
{
    public void Configure(EntityTypeBuilder<Attachment> builder)
    {
        builder.ToTable("attachments");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.UploaderId).HasColumnName("uploader_id");
        builder.Property(x => x.FileKey).HasColumnName("file_key").HasMaxLength(255);
        builder.Property(x => x.MimeType).HasColumnName("mime_type").HasMaxLength(100);
        builder.Property(x => x.SizeBytes).HasColumnName("size_bytes");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at");
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.UploaderId).OnDelete(DeleteBehavior.NoAction);
    }
}

internal sealed class AttachmentRepository(AppDbContext db) : IAttachmentRepository
{
    public async Task AddAsync(Attachment attachment, CancellationToken cancellationToken) => await db.Set<Attachment>().AddAsync(attachment, cancellationToken);

    public async Task<IReadOnlyList<Attachment>> FindManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        await db.Set<Attachment>().AsNoTracking().Where(a => ids.Contains(a.Id)).ToListAsync(cancellationToken);
}

internal sealed class ChatRepository(AppDbContext db) : IChatRepository
{
    public Task<Conversation?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        db.Conversations.FirstOrDefaultAsync(c => c.Id == id, cancellationToken);

    public Task<Conversation?> FindBetweenAsync(Guid customerId, Guid providerId, CancellationToken cancellationToken) =>
        db.Conversations.FirstOrDefaultAsync(c => c.CustomerId == customerId && c.ProviderId == providerId, cancellationToken);

    public async Task<ChatStanding> GetStandingAsync(Guid customerId, Guid providerId, CancellationToken cancellationToken)
    {
        var bookings = await db.Bookings.AsNoTracking()
            .Where(b => b.CustomerId == customerId && b.ProviderId == providerId)
            .OrderByDescending(b => b.CreatedAt).ThenByDescending(b => b.Id)
            .Select(b => new { b.Id, b.Status })
            .ToListAsync(cancellationToken);
        var verified = await db.ProviderApplications.AsNoTracking()
            .AnyAsync(p => p.Id == providerId && p.Status == ProviderStatus.Verified, cancellationToken);
        var left = await db.Users.AsNoTracking()
            .AnyAsync(u => (u.Id == customerId || u.Id == providerId) && u.Status == UserStatus.Deleted, cancellationToken);
        return new ChatStanding(bookings.FirstOrDefault()?.Id, bookings.Any(b => Conversation.BookingAllowsChat(b.Status)), verified, left);
    }

    public async Task AddAsync(Conversation conversation, CancellationToken cancellationToken) => await db.Conversations.AddAsync(conversation, cancellationToken);

    public async Task AddMessageAsync(Message message, CancellationToken cancellationToken) => await db.Messages.AddAsync(message, cancellationToken);

    public async Task<IReadOnlyList<Message>> ListMessagesAsync(Guid conversationId, DateTimeOffset? before, int limit, CancellationToken cancellationToken)
    {
        var query = db.Messages.AsNoTracking().Where(m => m.ConversationId == conversationId);
        if (before is { } cutoff)
        {
            query = query.Where(m => m.SentAt < cutoff);
        }

        return await query.OrderByDescending(m => m.SentAt).ThenByDescending(m => m.Id).Take(limit).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Guid>> ListBookingPhotosAsync(Guid bookingId, CancellationToken cancellationToken) =>
        await db.Messages.AsNoTracking()
            .Where(m => m.BookingId == bookingId && m.AttachmentId != null)
            .Select(m => m.AttachmentId!.Value)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Message>> ListUnreadAsync(Guid conversationId, Guid readerId, CancellationToken cancellationToken) =>
        await db.Messages
            .Where(m => m.ConversationId == conversationId && m.SenderId != readerId && m.ReadAt == null)
            .ToListAsync(cancellationToken);

    public async Task<(IReadOnlyList<ConversationSummary> Items, int Total)> ListSummariesAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken)
    {
        var mine = db.Conversations.AsNoTracking().Where(c => c.CustomerId == userId || c.ProviderId == userId);
        var total = await mine.CountAsync(cancellationToken);

        // Simple single-value subqueries, which EF turns into one SQL statement.
        var rows = await mine
            .Select(c => new
            {
                c.Id,
                c.CustomerId,
                c.ProviderId,
                c.CreatedAt,

                // Their newest booking together.
                BookingId = db.Bookings.Where(b => b.CustomerId == c.CustomerId && b.ProviderId == c.ProviderId)
                    .OrderByDescending(b => b.CreatedAt).ThenByDescending(b => b.Id).Select(b => (Guid?)b.Id).FirstOrDefault(),
                BookingCode = db.Bookings.Where(b => b.CustomerId == c.CustomerId && b.ProviderId == c.ProviderId)
                    .OrderByDescending(b => b.CreatedAt).ThenByDescending(b => b.Id).Select(b => b.Code).FirstOrDefault(),

                // A customer sees the provider's business name; a provider sees the customer's name.
                OtherName = c.CustomerId == userId
                    ? db.ProviderApplications.Where(p => p.Id == c.ProviderId).Select(p => p.BusinessName).FirstOrDefault()
                    : db.Users.Where(u => u.Id == c.CustomerId).Select(u => u.DisplayName).FirstOrDefault(),
                LastBody = db.Messages.Where(m => m.ConversationId == c.Id).OrderByDescending(m => m.SentAt).Select(m => m.Body).FirstOrDefault(),
                LastAt = db.Messages.Where(m => m.ConversationId == c.Id).Max(m => (DateTimeOffset?)m.SentAt),
                Unread = db.Messages.Count(m => m.ConversationId == c.Id && m.SenderId != userId && m.ReadAt == null),
            })
            .OrderByDescending(r => r.LastAt ?? r.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return (rows.Select(r => new ConversationSummary(
            r.Id, r.BookingId, r.BookingCode, r.CustomerId, r.ProviderId, r.OtherName ?? "CamCare user",
            r.LastBody, r.LastAt, r.Unread, r.CreatedAt)).ToList(), total);
    }
}
