using System.Security.Claims;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using CamCare.Application.Abstractions;
using CamCare.Domain.Auth;

namespace CamCare.Infrastructure.Auth;

/// <summary>Creates short-lived access tokens signed with HMAC-SHA256. Roles and the sign-in methods travel as claims.</summary>
internal sealed class JwtAccessTokenIssuer(IOptions<JwtOptions> options) : IAccessTokenIssuer
{
    private readonly JsonWebTokenHandler _handler = new();
    private readonly JwtOptions _options = options.Value;

    public AccessToken Issue(User user, IReadOnlyCollection<string> authMethods, DateTimeOffset now)
    {
        var expires = now.AddMinutes(_options.AccessTokenMinutes);

        var claims = new List<Claim>
        {
            new("sub", user.Id.ToString()),
            new("name", user.DisplayName),
        };
        claims.AddRange(user.Roles.Select(role => new Claim("role", Roles.Name(role))));
        claims.AddRange(authMethods.Select(method => new Claim("amr", method)));

        var descriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            Issuer = _options.Issuer,
            Audience = _options.Audience,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expires.UtcDateTime,
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Convert.FromBase64String(_options.SigningKey)),
                SecurityAlgorithms.HmacSha256),
        };

        return new AccessToken(_handler.CreateToken(descriptor), expires);
    }
}
