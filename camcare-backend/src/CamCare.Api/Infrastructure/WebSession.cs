using CamCare.Api.Endpoints;

namespace CamCare.Api.Infrastructure;

/// <summary>
/// How the web platform keeps people signed in (decided in Phase 10).
/// The iOS app gets the refresh token in the JSON body and keeps it in the Keychain. A browser has no equally safe
/// place: anything page scripts can read, an injected script can steal. So when a request says it comes from the web
/// app (header <c>X-CamCare-Client: web</c>), the refresh token goes into a cookie that scripts cannot read
/// (HttpOnly), is only sent to the sign-in routes (Path), never on requests started by other sites (SameSite=Strict),
/// and only over HTTPS outside development (Secure). The access token stays in the page's memory for 15 minutes.
/// <para>
/// Cross-site request forgery: routes only read the cookie when the custom header is present. Other sites cannot add
/// that header without a CORS preflight, which this API does not allow, and SameSite=Strict already keeps the cookie
/// away from their requests.
/// </para>
/// </summary>
public static class WebSession
{
    public const string ClientHeader = "X-CamCare-Client";
    public const string CookieName = "camcare_refresh";
    public const string CookiePath = "/api/v1/auth";

    public static bool IsWebClient(HttpRequest request) =>
        string.Equals(request.Headers[ClientHeader], "web", StringComparison.OrdinalIgnoreCase);

    /// <summary>The refresh token: from the body for the iOS app, from the cookie for the web app.</summary>
    public static string? RefreshTokenFrom(HttpRequest request, string? fromBody) =>
        !string.IsNullOrWhiteSpace(fromBody) ? fromBody
        : IsWebClient(request) ? request.Cookies[CookieName]
        : null;

    /// <summary>
    /// The answer to a successful sign-in or refresh. For the web app the refresh token moves into the cookie and is
    /// left out of the body.
    /// </summary>
    public static IResult TokenAnswer(HttpContext context, TokenResponse tokens)
    {
        if (!IsWebClient(context.Request))
        {
            return Results.Ok(tokens);
        }

        context.Response.Cookies.Append(CookieName, tokens.RefreshToken!, Options(context, tokens.RefreshTokenExpiresAt));
        return Results.Ok(tokens with { RefreshToken = null });
    }

    public static void Clear(HttpContext context)
    {
        if (IsWebClient(context.Request))
        {
            context.Response.Cookies.Delete(CookieName, Options(context, null));
        }
    }

    private static CookieOptions Options(HttpContext context, DateTimeOffset? expires)
    {
        var environment = context.RequestServices.GetRequiredService<IWebHostEnvironment>();
        return new CookieOptions
        {
            HttpOnly = true,
            // Browsers allow Secure cookies on http://localhost, but not on a phone testing against http://192.168.x.x,
            // so development only sets it when the request really is HTTPS. Everywhere else it is always set.
            Secure = context.Request.IsHttps || !environment.IsDevelopment(),
            SameSite = SameSiteMode.Strict,
            Path = CookiePath,
            Expires = expires,
            IsEssential = true,
        };
    }
}
