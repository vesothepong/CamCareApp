using System.ComponentModel.DataAnnotations;

namespace CamCare.Api.Infrastructure;

/// <summary>Settings for the web layer. They are validated when the application starts.</summary>
public sealed class ApiOptions
{
    public const string Section = "Api";

    [Range(1, 10_000)]
    public int RequestsPerMinute { get; set; } = 120;

    /// <summary>Calls per minute and address allowed on the sign-in routes.</summary>
    [Range(1, 1000)]
    public int AuthRequestsPerMinute { get; set; } = 10;

    /// <summary>Session renewals per minute and address. They happen by themselves, for everybody behind one address.</summary>
    [Range(1, 10_000)]
    public int RefreshRequestsPerMinute { get; set; } = 100;

    /// <summary>Origins of the provider and admin web platform that may call the API from a browser.</summary>
    public string[] AllowedOrigins { get; set; } = [];

    /// <summary>
    /// Reverse proxies (addresses like 10.0.0.5, or networks like 172.18.0.0/16) whose X-Forwarded-For header is believed.
    /// Without this the proxy's own address is the client address: every user would share one rate limit. Headers from
    /// any other address are ignored, so a client cannot pick its own address to get around the limits.
    /// </summary>
    public string[] TrustedProxies { get; set; } = [];

    /// <summary>Largest request body accepted, in bytes. Uploads are 5 MB (photos) and 8 MB (PDF documents).</summary>
    [Range(1_000_000, 100_000_000)]
    public long MaxRequestBodyBytes { get; set; } = 10 * 1024 * 1024;
}
