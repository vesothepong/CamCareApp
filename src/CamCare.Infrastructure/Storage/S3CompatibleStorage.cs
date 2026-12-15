using System.Net.Http.Headers;
using System.Security.Cryptography;
using CamCare.Application.Abstractions;

namespace CamCare.Infrastructure.Storage;

/// <summary>Where the private bucket is and how to sign in to it. For Cloudflare R2 the region is "auto".</summary>
internal sealed record S3Settings(Uri Endpoint, string Bucket, string AccessKeyId, string SecretAccessKey, string Region);

/// <summary>
/// Files in a private S3-compatible bucket (Cloudflare R2 by default). Uploads and deletes are signed requests;
/// reads are presigned links that expire. Objects are addressed as {endpoint}/{bucket}/{key}.
/// </summary>
internal sealed class S3CompatibleStorage(HttpClient http, S3Settings settings, Func<DateTimeOffset> clock) : IFileStorage
{
    public async Task PutAsync(string key, byte[] content, string contentType, CancellationToken cancellationToken)
    {
        using var request = Signed(HttpMethod.Put, key, SHA256.HashData(content));
        request.Content = new ByteArrayContent(content);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        await SendAsync(request, "upload", cancellationToken);
    }

    public Uri GetReadUrl(string key, TimeSpan validFor) =>
        S3Signer.PresignGet(ObjectUri(key), settings.AccessKeyId, settings.SecretAccessKey, settings.Region, clock(), validFor);

    public async Task DeleteAsync(string key, CancellationToken cancellationToken)
    {
        using var request = Signed(HttpMethod.Delete, key, []);
        await SendAsync(request, "delete", cancellationToken);
    }

    private Uri ObjectUri(string key) =>
        new($"{settings.Endpoint.GetLeftPart(UriPartial.Authority)}/{Uri.EscapeDataString(settings.Bucket)}/{string.Join('/', key.Split('/').Select(Uri.EscapeDataString))}");

    private HttpRequestMessage Signed(HttpMethod method, string key, byte[] payloadSha256)
    {
        var uri = ObjectUri(key);
        var now = clock();
        var payloadHash = S3Signer.Hex(payloadSha256.Length == 0 ? SHA256.HashData([]) : payloadSha256);
        var headers = new Dictionary<string, string>
        {
            ["host"] = S3Signer.Host(uri),
            ["x-amz-content-sha256"] = payloadHash,
            ["x-amz-date"] = S3Signer.AmzDate(now),
        };
        var (signature, signedHeaders) = S3Signer.Sign(method.Method, uri.AbsolutePath, new Dictionary<string, string>(), headers,
            payloadHash, settings.SecretAccessKey, settings.Region, now);

        var request = new HttpRequestMessage(method, uri);
        request.Headers.TryAddWithoutValidation("x-amz-content-sha256", payloadHash);
        request.Headers.TryAddWithoutValidation("x-amz-date", headers["x-amz-date"]);
        request.Headers.TryAddWithoutValidation("Authorization",
            $"{S3Signer.Algorithm} Credential={settings.AccessKeyId}/{headers["x-amz-date"][..8]}/{settings.Region}/s3/aws4_request, SignedHeaders={signedHeaders}, Signature={signature}");
        return request;
    }

    private async Task SendAsync(HttpRequestMessage request, string what, CancellationToken cancellationToken)
    {
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new StorageUnavailableException($"File storage could not be reached for the {what}.", ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new StorageUnavailableException($"File storage did not answer the {what} in time.", ex);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                // The answer may name the bucket, never the keys. Read only the start of it. 403 usually means a wrong or deleted key.
                var body = await response.Content.ReadAsStringAsync(cancellationToken);
                throw new StorageUnavailableException($"File storage refused the {what} ({(int)response.StatusCode}): {(body.Length > 300 ? body[..300] : body)}");
            }
        }
    }
}
