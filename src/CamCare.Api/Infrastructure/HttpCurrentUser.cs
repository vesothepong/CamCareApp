using System.Security.Claims;
using CamCare.Application.Abstractions;

namespace CamCare.Api.Infrastructure;

/// <summary>Reads the signed-in user from the request. Phase 6 adds the JWT sign-in that fills these claims.</summary>
public sealed class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    public Guid? UserId
    {
        get
        {
            var principal = accessor.HttpContext?.User;
            var raw = principal?.FindFirstValue(ClaimTypes.NameIdentifier) ?? principal?.FindFirstValue("sub");
            return Guid.TryParse(raw, out var id) ? id : null;
        }
    }

    public bool IsInRole(string role) => accessor.HttpContext?.User.IsInRole(role) ?? false;

    public bool HasAuthMethod(string method) => accessor.HttpContext?.User.FindAll("amr").Any(claim => claim.Value == method) ?? false;
}
