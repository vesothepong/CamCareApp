using System.Security.Cryptography;
using System.Text;
using CamCare.Domain.Common;

namespace CamCare.Domain.Auth;

public enum OtpCheck { Ok, Wrong, Expired, TooManyAttempts, AlreadyUsed }

/// <summary>
/// A one-time code sent to a phone. Only a keyed hash of the code is stored. A code works once, expires after five minutes,
/// and is locked after five wrong guesses.
/// </summary>
public sealed class OtpChallenge : Entity
{
    public const int MaxAttempts = 5;
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    private OtpChallenge()
    {
    }

    public string Phone { get; private set; } = null!;
    public string CodeHash { get; private set; } = null!;
    public DateTimeOffset ExpiresAt { get; private set; }
    public int Attempts { get; private set; }
    public DateTimeOffset? ConsumedAt { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    public static OtpChallenge Create(PhoneNumber phone, string codeHash, DateTimeOffset now) => new()
    {
        Phone = phone.E164,
        CodeHash = codeHash,
        CreatedAt = now,
        ExpiresAt = now + Lifetime,
    };

    public bool IsOpen(DateTimeOffset now) => ConsumedAt is null && now < ExpiresAt && Attempts < MaxAttempts;

    public OtpCheck Verify(string candidateHash, DateTimeOffset now)
    {
        if (ConsumedAt is not null)
        {
            return OtpCheck.AlreadyUsed;
        }

        if (now >= ExpiresAt)
        {
            return OtpCheck.Expired;
        }

        if (Attempts >= MaxAttempts)
        {
            return OtpCheck.TooManyAttempts;
        }

        Attempts++;
        var same = CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(candidateHash), Encoding.UTF8.GetBytes(CodeHash));
        if (!same)
        {
            return OtpCheck.Wrong;
        }

        ConsumedAt = now;
        return OtpCheck.Ok;
    }
}
