using System.ComponentModel.DataAnnotations;

namespace CamCare.Infrastructure.Auth;

/// <summary>Settings for tokens. Checked when the application starts, so a weak or missing key stops it from running.</summary>
public sealed class JwtOptions
{
    public const string Section = "Auth:Jwt";

    [Required]
    public string Issuer { get; set; } = "camcare";

    [Required]
    public string Audience { get; set; } = "camcare-clients";

    /// <summary>A random secret of at least 32 bytes, written in Base64. Create one with: openssl rand -base64 48</summary>
    [Required]
    public string SigningKey { get; set; } = string.Empty;

    [Range(1, 120)]
    public int AccessTokenMinutes { get; set; } = 15;

    [Range(1, 90)]
    public int RefreshTokenDays { get; set; } = 30;

    public static bool IsStrongKey(string? base64)
    {
        if (string.IsNullOrWhiteSpace(base64))
        {
            return false;
        }

        try
        {
            return Convert.FromBase64String(base64).Length >= 32;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
