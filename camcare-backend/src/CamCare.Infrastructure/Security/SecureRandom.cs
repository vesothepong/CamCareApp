using System.Security.Cryptography;
using CamCare.Application.Abstractions;

namespace CamCare.Infrastructure.Security;

public sealed class SecureRandom : ISecureRandom
{
    public string OtpCode() => RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>256 random bits as URL-safe text, used for refresh tokens.</summary>
    public string Token() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public byte[] Bytes(int count) => RandomNumberGenerator.GetBytes(count);
}
