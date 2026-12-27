using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using CamCare.Application.Abstractions;

namespace CamCare.Infrastructure.Storage;

/// <summary>
/// Development fallback when R2 is not set: files in a folder (a Docker volume), with a size cap so a small disk never fills.
/// Links are signed and expire, like R2's, and are served by the API's /api/v1/files route.
/// </summary>
internal sealed partial class LocalFileStorage(string root, long capBytes, Uri publicBaseUrl, byte[] signingKey, Func<DateTimeOffset> clock) : IFileStorage, ISignedFileReader
{
    public async Task PutAsync(string key, byte[] content, string contentType, CancellationToken cancellationToken)
    {
        var path = PathFor(key);
        var used = Directory.Exists(root) ? new DirectoryInfo(root).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) : 0;
        if (used + content.Length > capBytes)
        {
            throw new StorageFullException($"Local photo storage is full ({capBytes / (1024 * 1024)} MB). Reset test data with 'docker compose down -v', or set up Cloudflare R2.");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, content, cancellationToken);
    }

    public Uri GetReadUrl(string key, TimeSpan validFor)
    {
        var expires = clock().Add(validFor).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        return new Uri(publicBaseUrl, $"api/v1/files/{key}?expires={expires}&sig={Signature(key, expires)}");
    }

    public Task DeleteAsync(string key, CancellationToken cancellationToken)
    {
        var path = PathFor(key);
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        return Task.CompletedTask;
    }

    /// <summary>The file for a link, if the link is genuine and not expired. Otherwise null.</summary>
    public string? Open(string key, string? expires, string? sig)
    {
        if (!KeyPattern().IsMatch(key) || expires is null || sig is null
            || !long.TryParse(expires, NumberStyles.None, CultureInfo.InvariantCulture, out var unix)
            || clock().ToUnixTimeSeconds() > unix
            || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Signature(key, expires)), Encoding.ASCII.GetBytes(sig)))
        {
            return null;
        }

        var path = PathFor(key);
        return File.Exists(path) ? path : null;
    }

    (string Path, string ContentType)? ISignedFileReader.Open(string key, string? expires, string? signature) =>
        Open(key, expires, signature) is { } path ? (path, ContentType(key)) : null;

    public static string ContentType(string key) =>
        key.EndsWith(".png", StringComparison.Ordinal) ? "image/png"
        : key.EndsWith(".pdf", StringComparison.Ordinal) ? "application/pdf"
        : "image/jpeg";

    private string PathFor(string key) =>
        KeyPattern().IsMatch(key) ? Path.Combine(root, key.Replace('/', Path.DirectorySeparatorChar)) : throw new ArgumentException("Invalid file key.", nameof(key));

    private string Signature(string key, string expires) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(signingKey, Encoding.UTF8.GetBytes(key + "\n" + expires)));

    // Only the names the API itself makes: chat/ and problems/{32 hex}/{32 hex}.jpg or .png, provider-docs/{32 hex}/{32 hex}.jpg,
    // .png or .pdf (application documents), and provider-photos/{32 hex}/{32 hex}.jpg or .png. Nothing else can be read or written.
    [GeneratedRegex("^((chat|problems|receipts|provider-photos)/[0-9a-f]{32}/[0-9a-f]{32}\\.(jpg|png)|provider-docs/[0-9a-f]{32}/[0-9a-f]{32}\\.(jpg|png|pdf))$")]
    private static partial Regex KeyPattern();
}
