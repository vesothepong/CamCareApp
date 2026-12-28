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

    public Task<bool> HasLiveTokenAsync(Guid familyId, DateTimeOffset now, CancellationToken cancellationToken) =>
        db.RefreshTokens.AnyAsync(t => t.FamilyId == familyId && t.RevokedAt == null && t.ExpiresAt > now, cancellationToken);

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

    public async Task<(IReadOnlyList<DecidedApplicationSummary> Items, int Total)> ListDecidedAsync(bool approved, string? search, int page, int pageSize, CancellationToken cancellationToken)
    {
        var decided = db.ProviderApplications.AsNoTracking()
            .Where(a => db.Users.Any(u => u.Id == a.Id && u.Status != CamCare.Domain.UserStatus.Deleted));
        decided = approved
            ? decided.Where(a => a.Status == CamCare.Domain.ProviderStatus.Verified || a.Status == CamCare.Domain.ProviderStatus.Suspended)
            : decided.Where(a => a.Status == CamCare.Domain.ProviderStatus.Rejected);
        if (search is not null)
        {
            var like = AdminQueries.Like(search);
            decided = decided.Where(a => EF.Functions.ILike(a.BusinessName, like));
        }

        var total = await decided.CountAsync(cancellationToken);
        var rows = await decided
            .OrderByDescending(a => a.Verifications.Max(v => v.DecidedAt) ?? a.VerifiedAt ?? a.UpdatedAt)
            .ThenBy(a => a.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(a => new { a.Id, a.BusinessName, a.Type, a.Status, a.VerifiedAt })
            .ToListAsync(cancellationToken);

        // One more query for the latest decision of each row on this page, with the admin's name.
        var ids = rows.Select(r => r.Id).ToList();
        var decisions = await db.Set<ProviderVerification>().AsNoTracking()
            .Where(v => ids.Contains(v.ProviderId) && v.DecidedAt != null)
            .Select(v => new
            {
                v.ProviderId,
                v.SubmittedAt,
                v.DecidedAt,
                v.DecisionNote,
                Admin = db.Users.Where(u => u.Id == v.DecidedBy).Select(u => u.DisplayName).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);

        return (rows.Select(r =>
        {
            var last = decisions.Where(d => d.ProviderId == r.Id).OrderByDescending(d => d.DecidedAt).FirstOrDefault();
            return new DecidedApplicationSummary(r.Id, r.BusinessName, r.Type, r.Status, last?.SubmittedAt, last?.DecidedAt ?? r.VerifiedAt, last?.Admin, last?.DecisionNote);
        }).ToList(), total);
    }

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
