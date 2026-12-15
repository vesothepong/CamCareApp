using Microsoft.EntityFrameworkCore;
using CamCare.Application.Abstractions;
using CamCare.Domain.Auth;
using CamCare.Domain.Providers;

namespace CamCare.Infrastructure.Persistence;

internal sealed class UserRepository(AppDbContext db) : IUserRepository
{
    public Task<User?> FindByIdAsync(Guid id, CancellationToken cancellationToken) =>
        db.Users.Include(u => u.RoleLinks).FirstOrDefaultAsync(u => u.Id == id, cancellationToken);

    public Task<User?> FindByPhoneAsync(string phoneE164, CancellationToken cancellationToken) =>
        db.Users.Include(u => u.RoleLinks).FirstOrDefaultAsync(u => u.Phone == phoneE164, cancellationToken);

    public Task<User?> FindByEmailAsync(string email, CancellationToken cancellationToken) =>
        db.Users.Include(u => u.RoleLinks).FirstOrDefaultAsync(u => u.Email == email, cancellationToken);

    public async Task AddAsync(User user, CancellationToken cancellationToken) => await db.Users.AddAsync(user, cancellationToken);
}

internal sealed class OtpRepository(AppDbContext db) : IOtpRepository
{
    public async Task AddAsync(OtpChallenge challenge, CancellationToken cancellationToken) => await db.OtpChallenges.AddAsync(challenge, cancellationToken);

    public Task<OtpChallenge?> FindOpenAsync(string phoneE164, DateTimeOffset now, CancellationToken cancellationToken) =>
        db.OtpChallenges
            .Where(c => c.Phone == phoneE164 && c.ConsumedAt == null && c.ExpiresAt > now && c.Attempts < OtpChallenge.MaxAttempts)
            .OrderByDescending(c => c.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<int> CountSinceAsync(string phoneE164, DateTimeOffset since, CancellationToken cancellationToken) =>
        db.OtpChallenges.CountAsync(c => c.Phone == phoneE164 && c.CreatedAt >= since, cancellationToken);

    public Task<DateTimeOffset?> LastCreatedAsync(string phoneE164, CancellationToken cancellationToken) =>
        db.OtpChallenges.Where(c => c.Phone == phoneE164).MaxAsync(c => (DateTimeOffset?)c.CreatedAt, cancellationToken);
}

internal sealed class RefreshTokenRepository(AppDbContext db) : IRefreshTokenRepository
{
    public async Task AddAsync(RefreshToken token, CancellationToken cancellationToken) => await db.RefreshTokens.AddAsync(token, cancellationToken);

    public Task<RefreshToken?> FindByHashAsync(string tokenHash, CancellationToken cancellationToken) =>
        db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == tokenHash, cancellationToken);

    public Task RevokeFamilyAsync(Guid familyId, DateTimeOffset now, CancellationToken cancellationToken) =>
        db.RefreshTokens.Where(t => t.FamilyId == familyId && t.RevokedAt == null)
            .ExecuteUpdateAsync(set => set.SetProperty(t => t.RevokedAt, now), cancellationToken);

    public Task RevokeAllForUserAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken) =>
        db.RefreshTokens.Where(t => t.UserId == userId && t.RevokedAt == null)
            .ExecuteUpdateAsync(set => set.SetProperty(t => t.RevokedAt, now), cancellationToken);
}

internal sealed class ProviderApplicationRepository(AppDbContext db) : IProviderApplicationRepository
{
    public Task<ProviderApplication?> FindAsync(Guid providerUserId, CancellationToken cancellationToken) =>
        db.ProviderApplications
            .Include(a => a.Documents)
            .Include(a => a.Verifications)
            .Include(a => a.Categories)
            .FirstOrDefaultAsync(a => a.Id == providerUserId, cancellationToken);

    public async Task AddAsync(ProviderApplication application, CancellationToken cancellationToken) =>
        await db.ProviderApplications.AddAsync(application, cancellationToken);

    public async Task<IReadOnlyList<PendingApplicationSummary>> ListPendingAsync(CancellationToken cancellationToken) =>
        await db.ProviderApplications.AsNoTracking()
            .Where(a => a.Status == CamCare.Domain.ProviderStatus.Pending)
            .OrderBy(a => a.UpdatedAt)
            .Select(a => new PendingApplicationSummary(
                a.Id,
                a.BusinessName,
                a.Type,
                a.Verifications.OrderByDescending(v => v.SubmittedAt).Select(v => v.SubmittedAt).FirstOrDefault(),
                a.Documents.Count))
            .ToListAsync(cancellationToken);

    public Task<int> CountActiveCategoriesAsync(IReadOnlyCollection<Guid> categoryIds, CancellationToken cancellationToken) =>
        db.Categories.CountAsync(c => categoryIds.Contains(c.Id) && c.IsActive, cancellationToken);

    public async Task<IReadOnlyCollection<string>> RequiredDocTypesAsync(IReadOnlyCollection<Guid> categoryIds, CancellationToken cancellationToken) =>
        await db.CategoryRules.AsNoTracking()
            .Where(r => categoryIds.Contains(r.CategoryId) && r.IsRequired)
            .Select(r => r.DocType)
            .Distinct()
            .ToListAsync(cancellationToken);
}

/// <summary>Security events are added to the same transaction as the change they describe.</summary>
internal sealed class AuditLog(AppDbContext db, IClock clock) : IAuditLog
{
    public async Task RecordAsync(Guid? actorId, string action, string entityType, Guid? entityId, CancellationToken cancellationToken) =>
        await db.AuditRows.AddAsync(
            new AuditRow { ActorId = actorId, Action = action, EntityType = entityType, EntityId = entityId, CreatedAt = clock.UtcNow },
            cancellationToken);
}
