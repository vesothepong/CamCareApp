// Phase 8.5: photo checks, S3/R2 request signing (against Amazon's documented examples) and the local fallback.
using System.Net;
using CamCare.Application.Abstractions;
using CamCare.Application.Features.Chat;
using CamCare.Domain.Common;
using CamCare.Infrastructure.Storage;

internal static class StorageChecks
{
    // Amazon's example credentials and time from the S3 Signature Version 4 documentation.
    private const string ExampleSecret = "wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY";
    private static readonly DateTimeOffset ExampleTime = new(2013, 5, 24, 0, 0, 0, TimeSpan.Zero);

    public static void Run(Action<string, Func<bool>> check)
    {
        // ---- Signing (Amazon's published examples) ----
        check("S3 signing matches Amazon's 'GET object' example", () =>
        {
            var (signature, signed) = S3Signer.Sign("GET", "/test.txt", new Dictionary<string, string>(), new Dictionary<string, string>
            {
                ["Host"] = "examplebucket.s3.amazonaws.com",
                ["Range"] = "bytes=0-9",
                ["x-amz-content-sha256"] = S3Signer.EmptyPayloadHash,
                ["x-amz-date"] = "20130524T000000Z",
            }, S3Signer.EmptyPayloadHash, ExampleSecret, "us-east-1", ExampleTime);
            return signature == "f0e8bdb87c964420e857bd35b5d6ed310bd44f0170aba48dd91039c6036bdb41" && signed == "host;range;x-amz-content-sha256;x-amz-date";
        });
        check("a presigned link matches Amazon's example", () =>
        {
            var url = S3Signer.PresignGet(new Uri("https://examplebucket.s3.amazonaws.com/test.txt"), "AKIAIOSFODNN7EXAMPLE", ExampleSecret, "us-east-1", ExampleTime, TimeSpan.FromDays(1));
            return url.Query.Contains("X-Amz-Signature=aeeed9bbccd4d02ee5c0109b86d86835f995330da4c265957d157751f604d404", StringComparison.Ordinal)
                && url.Query.Contains("X-Amz-Credential=AKIAIOSFODNN7EXAMPLE%2F20130524%2Fus-east-1%2Fs3%2Faws4_request", StringComparison.Ordinal);
        });

        // ---- R2 storage client against a fake R2 ----
        var seen = new List<(string Method, string Path, string? Auth, string? Sha, string? Type, int Length)>();
        var r2 = new FakeHttp(async request =>
        {
            var body = request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync();
            seen.Add((request.Method.Method, request.RequestUri!.AbsolutePath, request.Headers.Authorization?.ToString() ?? request.Headers.GetValues("Authorization").FirstOrDefault(),
                request.Headers.GetValues("x-amz-content-sha256").FirstOrDefault(), request.Content?.Headers.ContentType?.MediaType, body.Length));
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        var settings = new S3Settings(new Uri("https://abc123.r2.cloudflarestorage.com"), "camcare-photos", "KEYID", "SECRET", "auto");
        var storage = new S3CompatibleStorage(new HttpClient(r2), settings, () => ExampleTime);
        const string key = "chat/0123456789abcdef0123456789abcdef/fedcba9876543210fedcba9876543210.jpg";
        storage.PutAsync(key, [1, 2, 3], "image/jpeg", CancellationToken.None).Wait();
        check("an upload is a signed PUT to {endpoint}/{bucket}/{key} with the content hash", () =>
            seen[0].Method == "PUT" && seen[0].Path == "/camcare-photos/" + key && seen[0].Type == "image/jpeg" && seen[0].Length == 3
            && seen[0].Sha == "039058c6f2c0cb492c533b0a4d14ef77cc0f78abccced5287d84a1a2011cfb81"
            && seen[0].Auth!.StartsWith("AWS4-HMAC-SHA256 Credential=KEYID/20130524/auto/s3/aws4_request, SignedHeaders=host;x-amz-content-sha256;x-amz-date, Signature=", StringComparison.Ordinal));
        storage.DeleteAsync(key, CancellationToken.None).Wait();
        check("a delete is a signed DELETE", () => seen[1].Method == "DELETE" && seen[1].Sha == S3Signer.EmptyPayloadHash);
        check("a read link is presigned, expires in 15 minutes and holds no secret", () =>
        {
            var url = storage.GetReadUrl(key, TimeSpan.FromMinutes(15)).ToString();
            return url.StartsWith("https://abc123.r2.cloudflarestorage.com/camcare-photos/" + key + "?", StringComparison.Ordinal)
                && url.Contains("X-Amz-Expires=900", StringComparison.Ordinal) && !url.Contains("SECRET", StringComparison.Ordinal);
        });
        var refusing = new S3CompatibleStorage(new HttpClient(new FakeHttp(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden)))), settings, () => ExampleTime);
        check("a refused upload is an error, never a silent success", () =>
        {
            try { refusing.PutAsync(key, [1], "image/jpeg", CancellationToken.None).GetAwaiter().GetResult(); return false; }
            catch (StorageUnavailableException) { return true; }
        });

        // ---- Local fallback ----
        var root = Path.Combine(Path.GetTempPath(), "camcare-files-" + Guid.NewGuid().ToString("N"));
        var now = ExampleTime;
        var local = new LocalFileStorage(root, capBytes: 10, new Uri("http://localhost:8080/"), new byte[32], () => now);
        local.PutAsync(key, [1, 2, 3, 4, 5, 6], "image/jpeg", CancellationToken.None).Wait();
        var link = local.GetReadUrl(key, TimeSpan.FromMinutes(15));
        var q = System.Web.HttpUtility.ParseQueryString(link.Query);
        check("a local link opens the file", () => local.Open(key, q["expires"], q["sig"]) is { } path && File.ReadAllBytes(path).Length == 6);
        check("a local link with a changed signature is refused", () => local.Open(key, q["expires"], new string('0', 64)) is null);
        check("a local link for another file is refused", () => local.Open(key.Replace("fedcba", "aaaaaa", StringComparison.Ordinal), q["expires"], q["sig"]) is null);
        check("a path outside the storage folder is refused", () => local.Open("../../etc/passwd", q["expires"], q["sig"]) is null);
        now = now.AddMinutes(16);
        check("a local link stops working after it expires", () => local.Open(key, q["expires"], q["sig"]) is null);
        check("the local cap refuses uploads that would fill the disk", () =>
        {
            try { local.PutAsync(key.Replace("fedcba", "bbbbbb", StringComparison.Ordinal), [1, 2, 3, 4, 5], "image/jpeg", CancellationToken.None).GetAwaiter().GetResult(); return false; }
            catch (StorageFullException) { return true; }
        });
        Directory.Delete(root, recursive: true);

        // ---- Photo cleaning ----
        var jpeg = TestImages.JpegWithGps(orientation: 6);
        var clean = PhotoCleaner.Clean(jpeg);
        check("a JPEG is recognised by its bytes", () => clean.MimeType == "image/jpeg");
        check("the GPS block, camera details and comments are removed", () =>
            !Contains(clean.Bytes, "GPS-SECRET"u8) && !Contains(clean.Bytes, "iPhone"u8) && !Contains(clean.Bytes, "COMMENT"u8) && !Contains(clean.Bytes, "IPTC-PLACE"u8));
        check("the orientation is kept, so the photo is not shown sideways", () => Contains(clean.Bytes, [0x01, 0x12, 0x00, 0x03, 0x00, 0x00, 0x00, 0x01, 0x00, 0x06]));
        check("the picture data itself is untouched", () => Contains(clean.Bytes, TestImages.ScanData));
        check("an upright photo gets no EXIF block at all", () => !Contains(PhotoCleaner.Clean(TestImages.JpegWithGps(orientation: 1)).Bytes, "Exif"u8));
        var png = PhotoCleaner.Clean(TestImages.PngWithText());
        check("a PNG keeps its image chunks and loses its text chunks", () =>
            png.MimeType == "image/png" && Contains(png.Bytes, "IDAT"u8) && Contains(png.Bytes, "IEND"u8) && !Contains(png.Bytes, "tEXt"u8) && !Contains(png.Bytes, "Location"u8));
        check("a file renamed to .jpg but not an image is refused", () => Refused(() => PhotoCleaner.Clean("<?php echo 1; ?>"u8.ToArray()), "photo.type"));
        check("a GIF is refused (JPEG and PNG only)", () => Refused(() => PhotoCleaner.Clean("GIF89a......"u8.ToArray()), "photo.type"));
        check("a cut-off JPEG is refused", () => Refused(() => PhotoCleaner.Clean(jpeg[..20]), "photo.invalid"));
        check("a photo over 5 MB is refused", () => Refused(() => PhotoCleaner.Clean(new byte[PhotoCleaner.MaxBytes + 1]), "photo.too_large"));
    }

    private static bool Refused(Action action, string code)
    {
        try { action(); return false; }
        catch (DomainException ex) { return ex.Code == code; }
    }

    private static bool Contains(byte[] haystack, ReadOnlySpan<byte> needle) => haystack.AsSpan().IndexOf(needle) >= 0;
}
