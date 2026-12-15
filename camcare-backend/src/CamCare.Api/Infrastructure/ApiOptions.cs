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

    /// <summary>Origins of the provider and admin web platform that may call the API from a browser.</summary>
    public string[] AllowedOrigins { get; set; } = [];
}
