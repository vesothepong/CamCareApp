using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace CamCare.Infrastructure.Storage;

/// <summary>
/// AWS Signature Version 4 for S3-compatible storage (Cloudflare R2, AWS S3, DigitalOcean Spaces).
/// Written with the .NET library only, and checked against the examples in Amazon's S3 documentation.
/// </summary>
internal static class S3Signer
{
    public const string Algorithm = "AWS4-HMAC-SHA256";
    public const string UnsignedPayload = "UNSIGNED-PAYLOAD";
    public static readonly string EmptyPayloadHash = Hex(SHA256.HashData([]));

    /// <summary>The signature for a request. Headers are signed by their lowercase names; the host header must be among them.</summary>
    public static (string Signature, string SignedHeaders) Sign(
        string method, string path, IReadOnlyDictionary<string, string> query, IReadOnlyDictionary<string, string> headers,
        string payloadHash, string secretKey, string region, DateTimeOffset now)
    {
        var amzDate = AmzDate(now);
        var date = amzDate[..8];

        var canonicalHeaders = headers
            .Select(h => (Name: h.Key.ToLowerInvariant(), Value: string.Join(' ', h.Value.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries))))
            .OrderBy(h => h.Name, StringComparer.Ordinal)
            .ToList();
        var signedHeaders = string.Join(';', canonicalHeaders.Select(h => h.Name));

        var canonicalRequest = string.Join('\n',
            method,
            EncodePath(path),
            CanonicalQuery(query),
            string.Concat(canonicalHeaders.Select(h => $"{h.Name}:{h.Value}\n")),
            signedHeaders,
            payloadHash);

        var scope = $"{date}/{region}/s3/aws4_request";
        var stringToSign = string.Join('\n', Algorithm, amzDate, scope, Hex(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalRequest))));

        var key = Hmac(Encoding.UTF8.GetBytes("AWS4" + secretKey), date);
        key = Hmac(key, region);
        key = Hmac(key, "s3");
        key = Hmac(key, "aws4_request");
        return (Hex(Hmac(key, stringToSign)), signedHeaders);
    }

    /// <summary>A link anyone holding it can use to download one object until it expires (at most 7 days).</summary>
    public static Uri PresignGet(Uri objectUri, string accessKey, string secretKey, string region, DateTimeOffset now, TimeSpan validFor)
    {
        var seconds = (int)Math.Clamp(validFor.TotalSeconds, 1, 604800);
        var amzDate = AmzDate(now);
        var query = new Dictionary<string, string>
        {
            ["X-Amz-Algorithm"] = Algorithm,
            ["X-Amz-Credential"] = $"{accessKey}/{amzDate[..8]}/{region}/s3/aws4_request",
            ["X-Amz-Date"] = amzDate,
            ["X-Amz-Expires"] = seconds.ToString(CultureInfo.InvariantCulture),
            ["X-Amz-SignedHeaders"] = "host",
        };

        var (signature, _) = Sign("GET", objectUri.AbsolutePath, query, new Dictionary<string, string> { ["host"] = Host(objectUri) },
            UnsignedPayload, secretKey, region, now);
        query["X-Amz-Signature"] = signature;
        return new Uri($"{objectUri.GetLeftPart(UriPartial.Path)}?{CanonicalQuery(query)}");
    }

    public static string AmzDate(DateTimeOffset now) => now.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);

    public static string Host(Uri uri) => uri.IsDefaultPort ? uri.Host : $"{uri.Host}:{uri.Port}";

    public static string Hex(byte[] bytes) => Convert.ToHexStringLower(bytes);

    // Each path segment is percent-encoded (RFC 3986 unreserved characters stay); the slashes stay.
    private static string EncodePath(string path) =>
        string.Join('/', Uri.UnescapeDataString(path).Split('/').Select(Uri.EscapeDataString));

    private static string CanonicalQuery(IReadOnlyDictionary<string, string> query) =>
        string.Join('&', query
            .Select(q => (Key: Uri.EscapeDataString(q.Key), Value: Uri.EscapeDataString(q.Value)))
            .OrderBy(q => q.Key, StringComparer.Ordinal)
            .Select(q => $"{q.Key}={q.Value}"));

    private static byte[] Hmac(byte[] key, string data) => HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(data));
}
