using CamCare.Api.Infrastructure;
using CamCare.Application.Abstractions;
using CamCare.Application.Auth;
using CamCare.Application.Features.Auth;

namespace CamCare.Api.Endpoints;

public sealed record RequestOtpBody(string Phone);

public sealed record VerifyOtpBody(string Phone, string Code, string? DisplayName);

public sealed record LoginBody(string Email, string Password, string? TotpCode);

public sealed record RefreshBody(string RefreshToken);

public sealed record ConfirmTotpBody(string Code);

public sealed record UpdateMeBody(string? DisplayName, string? Language);

public sealed record TokenResponse(string AccessToken, string TokenType, int ExpiresInSeconds, string RefreshToken, DateTimeOffset RefreshTokenExpiresAt, bool? IsNewUser)
{
    public static TokenResponse From(SessionTokens tokens, DateTimeOffset now, bool? isNewUser = null) =>
        new(tokens.AccessToken, "Bearer", Math.Max(0, (int)(tokens.AccessTokenExpiresAt - now).TotalSeconds), tokens.RefreshToken, tokens.RefreshTokenExpiresAt, isNewUser);
}

public static class AuthEndpoints
{
    public static RouteGroupBuilder MapAuthEndpoints(this RouteGroupBuilder v1)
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

        auth.MapPost("/otp/request", async (RequestOtpBody body, RequestOtpHandler handler, CancellationToken ct) =>
        {
            var result = await handler.HandleAsync(new RequestOtpCommand(body.Phone), ct);
            return result.IsSuccess ? Results.Accepted(value: result.Value) : result.Failure!.ToProblem();
        }).WithName("RequestOtp");

        auth.MapPost("/otp/verify", async (VerifyOtpBody body, VerifyOtpHandler handler, IClock clock, CancellationToken ct) =>
        {
            var result = await handler.HandleAsync(new VerifyOtpCommand(body.Phone, body.Code, body.DisplayName), ct);
            return result.IsSuccess ? Results.Ok(TokenResponse.From(result.Value!.Tokens, clock.UtcNow, result.Value.IsNewUser)) : result.Failure!.ToProblem();
        }).WithName("VerifyOtp");

        auth.MapPost("/login", async (LoginBody body, PasswordLoginHandler handler, IClock clock, CancellationToken ct) =>
        {
            var result = await handler.HandleAsync(new PasswordLoginCommand(body.Email, body.Password, body.TotpCode), ct);
            return result.IsSuccess ? Results.Ok(TokenResponse.From(result.Value!, clock.UtcNow)) : result.Failure!.ToProblem();
        }).WithName("PasswordLogin");

        auth.MapPost("/refresh", async (RefreshBody body, RefreshHandler handler, IClock clock, CancellationToken ct) =>
        {
            var result = await handler.HandleAsync(new RefreshCommand(body.RefreshToken), ct);
            return result.IsSuccess ? Results.Ok(TokenResponse.From(result.Value!, clock.UtcNow)) : result.Failure!.ToProblem();
        }).WithName("RefreshSession");

        auth.MapPost("/logout", async (RefreshBody body, LogoutHandler handler, CancellationToken ct) =>
        {
            await handler.HandleAsync(new LogoutCommand(body.RefreshToken), ct);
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
            (await handler.HandleAsync(new UpdateMeCommand(body.DisplayName, body.Language), ct)).ToOk())
            .WithTags("Authentication").WithName("UpdateMe");

        return v1;
    }
}
