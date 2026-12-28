using CamCare.Api.Infrastructure;
using CamCare.Application.Abstractions;
using CamCare.Application.Auth;
using CamCare.Application.Features.Auth;

namespace CamCare.Api.Endpoints;

public sealed record RequestOtpBody(string Phone);

public sealed record VerifyOtpBody(string Phone, string Code, string? DisplayName);

public sealed record LoginBody(string Email, string Password, string? TotpCode);

/// <summary>The iOS app sends the refresh token here; the web app leaves it out and the cookie is used (see <see cref="WebSession"/>).</summary>
public sealed record RefreshBody(string? RefreshToken);

public sealed record ConfirmTotpBody(string Code);

public sealed record UpdateMeBody(string? DisplayName, string? Language, string? Phone);

public sealed record RegisterBody(string Email, string Password, string DisplayName, string Phone, string? Language);

public sealed record ForgotPasswordBody(string Email);

public sealed record ResetPasswordBody(string Email, string Code, string NewPassword);

/// <summary>RefreshToken is null for the web app, which gets it as an HttpOnly cookie instead.</summary>
public sealed record TokenResponse(string AccessToken, string TokenType, int ExpiresInSeconds, string? RefreshToken, DateTimeOffset RefreshTokenExpiresAt, bool? IsNewUser)
{
    public static TokenResponse From(SessionTokens tokens, DateTimeOffset now, bool? isNewUser = null) =>
        new(tokens.AccessToken, "Bearer", Math.Max(0, (int)(tokens.AccessTokenExpiresAt - now).TotalSeconds), tokens.RefreshToken, tokens.RefreshTokenExpiresAt, isNewUser);
}

public static class AuthEndpoints
{
    /// <param name="v1">The /api/v1 group.</param>
    /// <param name="phoneCodes">
    /// Sign-in with a code by SMS. Customers and providers now use email and password, so these routes are only kept for
    /// development tools and tests (Development, or Auth:PhoneCodes = true).
    /// </param>
    public static RouteGroupBuilder MapAuthEndpoints(this RouteGroupBuilder v1, bool phoneCodes = true)
    {
        // Sign-in routes are public, limited to 10 calls a minute per address, and never cached.
        var auth = v1.MapGroup("/auth")
            .AllowAnonymous()
            .RequireRateLimiting("auth")
            .WithTags("Authentication")
            .AddEndpointFilter(async (context, next) =>
            {
                context.HttpContext.Response.Headers.CacheControl = "no-store";
                return await next(context);
            });

        auth.MapPost("/register", async (RegisterBody body, RegisterHandler handler, IClock clock, HttpContext http, CancellationToken ct) =>
        {
            var result = await handler.HandleAsync(new RegisterCommand(body.Email, body.Password, body.DisplayName, body.Phone, body.Language), ct);
            return result.IsSuccess ? WebSession.TokenAnswer(http, TokenResponse.From(result.Value!, clock.UtcNow, isNewUser: true)) : result.Failure!.ToProblem();
        }).WithName("Register");

        auth.MapPost("/password/forgot", async (ForgotPasswordBody body, ForgotPasswordHandler handler, CancellationToken ct) =>
        {
            var result = await handler.HandleAsync(new ForgotPasswordCommand(body.Email), ct);
            return result.IsSuccess ? Results.Accepted(value: result.Value) : result.Failure!.ToProblem();
        }).WithName("ForgotPassword");

        auth.MapPost("/password/reset", async (ResetPasswordBody body, ResetPasswordHandler handler, IClock clock, HttpContext http, CancellationToken ct) =>
        {
            var result = await handler.HandleAsync(new ResetPasswordCommand(body.Email, body.Code, body.NewPassword), ct);
            return result.IsSuccess ? WebSession.TokenAnswer(http, TokenResponse.From(result.Value!, clock.UtcNow)) : result.Failure!.ToProblem();
        }).WithName("ResetPassword");

        if (phoneCodes)
        {
            MapPhoneCodes(auth);
        }

        auth.MapPost("/login", async (LoginBody body, PasswordLoginHandler handler, IClock clock, HttpContext http, CancellationToken ct) =>
        {
            var result = await handler.HandleAsync(new PasswordLoginCommand(body.Email, body.Password, body.TotpCode), ct);
            return result.IsSuccess ? WebSession.TokenAnswer(http, TokenResponse.From(result.Value!, clock.UtcNow)) : result.Failure!.ToProblem();
        }).WithName("PasswordLogin");

        auth.MapPost("/refresh", async (RefreshBody? body, RefreshHandler handler, IClock clock, HttpContext http, CancellationToken ct) =>
        {
            var token = WebSession.RefreshTokenFrom(http.Request, body?.RefreshToken);
            if (token is null)
            {
                return Results.Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Sign in again.",
                    extensions: new Dictionary<string, object?> { ["code"] = "auth.refresh_missing" });
            }

            var result = await handler.HandleAsync(new RefreshCommand(token), ct);
            if (!result.IsSuccess)
            {
                WebSession.Clear(http); // a dead cookie is no use; the web app shows sign-in
                return result.Failure!.ToProblem();
            }

            return WebSession.TokenAnswer(http, TokenResponse.From(result.Value!, clock.UtcNow));
        }).RequireRateLimiting("refresh").WithName("RefreshSession"); // instead of the group's limit for signing in

        auth.MapPost("/logout", async (RefreshBody? body, LogoutHandler handler, HttpContext http, CancellationToken ct) =>
        {
            if (WebSession.RefreshTokenFrom(http.Request, body?.RefreshToken) is { } token)
            {
                await handler.HandleAsync(new LogoutCommand(token), ct);
            }

            WebSession.Clear(http);
            return Results.NoContent();
        }).WithName("Logout");

        // These two need a signed-in user, so they sit outside the anonymous group.
        v1.MapPost("/auth/logout-all", async (LogoutAllHandler handler, CancellationToken ct) =>
        {
            var result = await handler.HandleAsync(ct);
            return result.IsSuccess ? Results.NoContent() : result.Failure!.ToProblem();
        }).WithTags("Authentication").WithName("LogoutAll");

        v1.MapGet("/me", async (MeHandler handler, CancellationToken ct) =>
        {
            var result = await handler.HandleAsync(ct);
            return result.IsSuccess ? Results.Ok(result.Value) : result.Failure!.ToProblem();
        }).WithTags("Authentication").WithName("Me");

        v1.MapPatch("/me", async (UpdateMeBody body, UpdateMeHandler handler, CancellationToken ct) =>
            (await handler.HandleAsync(new UpdateMeCommand(body.DisplayName, body.Language, body.Phone), ct)).ToOk())
            .WithTags("Authentication").WithName("UpdateMe");

        return v1;
    }

    private static void MapPhoneCodes(RouteGroupBuilder auth)
    {
        auth.MapPost("/otp/request", async (RequestOtpBody body, RequestOtpHandler handler, CancellationToken ct) =>
        {
            var result = await handler.HandleAsync(new RequestOtpCommand(body.Phone), ct);
            return result.IsSuccess ? Results.Accepted(value: result.Value) : result.Failure!.ToProblem();
        }).WithName("RequestOtp");

        auth.MapPost("/otp/verify", async (VerifyOtpBody body, VerifyOtpHandler handler, IClock clock, HttpContext http, CancellationToken ct) =>
        {
            var result = await handler.HandleAsync(new VerifyOtpCommand(body.Phone, body.Code, body.DisplayName), ct);
            return result.IsSuccess ? WebSession.TokenAnswer(http, TokenResponse.From(result.Value!.Tokens, clock.UtcNow, result.Value.IsNewUser)) : result.Failure!.ToProblem();
        }).WithName("VerifyOtp");
    }
}
