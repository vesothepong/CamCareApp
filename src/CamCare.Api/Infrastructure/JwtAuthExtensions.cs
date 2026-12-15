using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using CamCare.Infrastructure.Auth;

namespace CamCare.Api.Infrastructure;

public static class JwtAuthExtensions
{
    /// <summary>Checks the signature, issuer, audience and expiry of every access token, and accepts only HMAC-SHA256.</summary>
    public static IServiceCollection AddJwtAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        var jwt = configuration.GetSection(JwtOptions.Section).Get<JwtOptions>() ?? new JwtOptions();
        if (!JwtOptions.IsStrongKey(jwt.SigningKey))
        {
            throw new InvalidOperationException("Auth:Jwt:SigningKey must be Base64 text of at least 32 bytes. Create one with: openssl rand -base64 48");
        }

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
        {
            options.MapInboundClaims = false;
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = jwt.Issuer,
                ValidateAudience = true,
                ValidAudience = jwt.Audience,
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(Convert.FromBase64String(jwt.SigningKey)),
                ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                ValidateLifetime = true,
                ClockSkew = TimeSpan.FromSeconds(30),
                NameClaimType = "name",
                RoleClaimType = "role",
            };

            // WebSockets cannot send an Authorization header, so the chat hub takes the token from the query string.
            // Only for the hub path, so tokens never appear in the URLs of ordinary API calls.
            options.Events = new JwtBearerEvents
            {
                OnMessageReceived = context =>
                {
                    var token = context.Request.Query["access_token"];
                    if (!string.IsNullOrEmpty(token) && context.HttpContext.Request.Path.StartsWithSegments(ChatHub.Path))
                    {
                        context.Token = token;
                    }

                    return Task.CompletedTask;
                },
            };
        });
        return services;
    }
}
