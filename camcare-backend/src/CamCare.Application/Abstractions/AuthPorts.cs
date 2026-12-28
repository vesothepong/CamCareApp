using CamCare.Domain;
using CamCare.Domain.Auth;
using CamCare.Domain.Providers;

namespace CamCare.Application.Abstractions;

public sealed record AuthSettings(TimeSpan AccessTokenLifetime, TimeSpan RefreshTokenLifetime);

public sealed record AccessToken(string Value, DateTimeOffset ExpiresAt);

public interface IAccessTokenIssuer
{
    AccessToken Issue(User user, IReadOnlyCollection<string> authMethods, DateTimeOffset now);
}

public interface IPasswordHasher
{
    string Hash(string password);

    bool Verify(string password, string hash, out bool needsRehash);

    /// <summary>Does the same work as a real check, so an unknown email takes as long as a wrong password.</summary>
    void VerifyDummy(string password);
}

public interface ISecretHasher
{
    string HashOtp(string phoneE164, string code);

    string HashRefreshToken(string token);
}

public interface ISecureRandom
{
    string OtpCode();

    string Token();

    byte[] Bytes(int count);
}

public interface IOtpSender
{
    Task SendAsync(PhoneNumber phone, string code, CancellationToken cancellationToken);
}

public interface ITotpSecretProtector
{
    string Protect(byte[] secret);

    byte[] Unprotect(string protectedValue);
}

public interface IAuditLog
{
    Task RecordAsync(Guid? actorId, string action, string entityType, Guid? entityId, CancellationToken cancellationToken);
}

public interface IUserRepository
{
    Task<User?> FindByIdAsync(Guid id, CancellationToken cancellationToken);

    Task<User?> FindByPhoneAsync(string phoneE164, CancellationToken cancellationToken);

    Task<User?> FindByEmailAsync(string email, CancellationToken cancellationToken);

    Task AddAsync(User user, CancellationToken cancellationToken);
}

public interface IOtpRepository
{
    Task AddAsync(OtpChallenge challenge, CancellationToken cancellationToken);

    /// <summary>The newest challenge that is not used, not expired and not locked.</summary>
    Task<OtpChallenge?> FindOpenAsync(string phoneE164, DateTimeOffset now, CancellationToken cancellationToken);

    Task<int> CountSinceAsync(string phoneE164, DateTimeOffset since, CancellationToken cancellationToken);

    Task<DateTimeOffset?> LastCreatedAsync(string phoneE164, CancellationToken cancellationToken);
}

public interface IRefreshTokenRepository
{
    Task AddAsync(RefreshToken token, CancellationToken cancellationToken);

    Task<RefreshToken?> FindByHashAsync(string tokenHash, CancellationToken cancellationToken);

    /// <summary>The session goes on: one of its tokens still works.</summary>
    Task<bool> HasLiveTokenAsync(Guid familyId, DateTimeOffset now, CancellationToken cancellationToken);

    Task RevokeFamilyAsync(Guid familyId, DateTimeOffset now, CancellationToken cancellationToken);

    Task RevokeAllForUserAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken);
}

public sealed record PendingApplicationSummary(Guid ProviderId, string BusinessName, ProviderType Type, DateTimeOffset SubmittedAt, int DocumentCount);

/// <summary>One decided application in the admin's history. A provider suspended later still counts as approved.</summary>
public sealed record DecidedApplicationSummary(
    Guid ProviderId, string BusinessName, ProviderType Type, ProviderStatus Status, DateTimeOffset? SubmittedAt, DateTimeOffset? DecidedAt, string? DecidedBy, string? Note);

public interface IProviderApplicationRepository
{
    Task<ProviderApplication?> FindAsync(Guid providerUserId, CancellationToken cancellationToken);

    Task AddAsync(ProviderApplication application, CancellationToken cancellationToken);

    Task<IReadOnlyList<PendingApplicationSummary>> ListPendingAsync(CancellationToken cancellationToken);

    /// <summary>Approved or rejected applications, the latest decision first, searched by business name.</summary>
    Task<(IReadOnlyList<DecidedApplicationSummary> Items, int Total)> ListDecidedAsync(bool approved, string? search, int page, int pageSize, CancellationToken cancellationToken);

    Task<int> CountActiveCategoriesAsync(IReadOnlyCollection<Guid> categoryIds, CancellationToken cancellationToken);

    /// <summary>The documents the chosen categories require (category_document_rules).</summary>
    Task<IReadOnlyCollection<string>> RequiredDocTypesAsync(IReadOnlyCollection<Guid> categoryIds, CancellationToken cancellationToken);
}

/// <summary>Forgets an account's remembered status, so a suspension or deletion applies to the very next request.</summary>
public interface IAccountStatusCache
{
    void Forget(Guid userId);
}
