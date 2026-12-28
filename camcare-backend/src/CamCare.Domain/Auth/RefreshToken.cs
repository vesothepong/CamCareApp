using CamCare.Domain.Common;

namespace CamCare.Domain.Auth;

/// <summary>
/// A long-lived sign-in token. It is used once: a refresh revokes it and issues a successor in the same family.
/// If a revoked token is shown again, someone copied it, so the whole family is revoked.
/// </summary>
public sealed class RefreshToken : Entity
{
    private RefreshToken()
    {
    }

    public Guid UserId { get; private set; }
    public string TokenHash { get; private set; } = null!;
    public Guid FamilyId { get; private set; }
    public string Amr { get; private set; } = string.Empty;
    public DateTimeOffset ExpiresAt { get; private set; }
    public DateTimeOffset? RevokedAt { get; private set; }
    public Guid? ReplacedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    public bool IsRevoked => RevokedAt is not null;

    /// <summary>
    /// Two tabs can renew at the same moment, and an answer can get lost on a bad connection: the token used up seconds ago
    /// then comes back, and that is not a copied one.
    /// </summary>
    public static readonly TimeSpan ReuseGrace = TimeSpan.FromSeconds(30);

    public bool WasJustReplaced(DateTimeOffset now) => ReplacedBy is not null && RevokedAt is { } used && now - used <= ReuseGrace;

    public bool IsExpired(DateTimeOffset now) => now >= ExpiresAt;

    public IReadOnlyList<string> AuthMethods => Amr.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    public static RefreshToken Issue(Guid userId, string tokenHash, Guid familyId, IEnumerable<string> authMethods, DateTimeOffset now, TimeSpan lifetime) => new()
    {
        UserId = userId,
        TokenHash = tokenHash,
        FamilyId = familyId,
        Amr = string.Join(' ', authMethods),
        CreatedAt = now,
        ExpiresAt = now + lifetime,
    };

    public void Revoke(DateTimeOffset now, Guid? replacedBy = null)
    {
        if (IsRevoked)
        {
            throw new DomainException("session.already_revoked", "This token was already revoked.");
        }

        RevokedAt = now;
        ReplacedBy = replacedBy;
    }
}
