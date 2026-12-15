using System.Security.Cryptography;
using System.Text;
using CamCare.Application.Abstractions;

namespace CamCare.Infrastructure.Security;

/// <summary>
/// Keyed hashes for one-time codes and refresh tokens. A one-time code has only a million possibilities, so it is hashed with a
/// secret server key: a stolen database alone cannot be used to work the codes out.
/// </summary>
public sealed class SecretHasher : ISecretHasher
{
    private readonly byte[] _key;

    public SecretHasher(byte[] key)
    {
        if (key is not { Length: >= 32 })
        {
            throw new ArgumentException("The hashing key must be at least 32 bytes.", nameof(key));
        }

        _key = key;
    }

    public string HashOtp(string phoneE164, string code) => Compute("otp", phoneE164 + ":" + code);

    public string HashRefreshToken(string token) => Compute("refresh", token);

    private string Compute(string purpose, string value) =>
        Convert.ToHexString(HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(purpose + ":" + value))).ToLowerInvariant();
}
