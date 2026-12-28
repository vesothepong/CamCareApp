using CamCare.Application.Abstractions;
using CamCare.Domain.Auth;

namespace CamCare.Application.Auth;

public sealed record SessionTokens(string AccessToken, DateTimeOffset AccessTokenExpiresAt, string RefreshToken, DateTimeOffset RefreshTokenExpiresAt);

/// <summary>Creates and rotates sessions. It adds records to the repositories; the caller saves them in its own transaction.</summary>
public sealed class SessionService(
    IRefreshTokenRepository tokens,
    IAccessTokenIssuer accessTokens,
    ISecureRandom random,
    ISecretHasher hasher,
    IClock clock,
    AuthSettings settings)
{
    public Task<SessionTokens> StartAsync(User user, IReadOnlyCollection<string> authMethods, CancellationToken cancellationToken) =>
        IssueAsync(user, Guid.NewGuid(), authMethods, previous: null, cancellationToken);

    public Task<SessionTokens> RotateAsync(RefreshToken previous, User user, CancellationToken cancellationToken) =>
        IssueAsync(user, previous.FamilyId, previous.AuthMethods, previous, cancellationToken);

    /// <summary>Another token for the same session, next to the one that already replaced <paramref name="used"/>.</summary>
    public Task<SessionTokens> ContinueAsync(RefreshToken used, User user, CancellationToken cancellationToken) =>
        IssueAsync(user, used.FamilyId, used.AuthMethods, previous: null, cancellationToken);

    private async Task<SessionTokens> IssueAsync(User user, Guid familyId, IReadOnlyCollection<string> authMethods, RefreshToken? previous, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        var raw = random.Token();
        var refresh = RefreshToken.Issue(user.Id, hasher.HashRefreshToken(raw), familyId, authMethods, now, settings.RefreshTokenLifetime);
        previous?.Revoke(now, refresh.Id);
        await tokens.AddAsync(refresh, cancellationToken);

        var access = accessTokens.Issue(user, authMethods, now);
        return new SessionTokens(access.Value, access.ExpiresAt, raw, refresh.ExpiresAt);
    }
}
