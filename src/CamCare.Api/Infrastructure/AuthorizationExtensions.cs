using Microsoft.AspNetCore.Authorization;
using CamCare.Domain.Auth;

namespace CamCare.Api.Infrastructure;

public static class AuthorizationExtensions
{
    /// <summary>
    /// Secure by default: every endpoint needs a signed-in user unless it says AllowAnonymous.
    /// Admin work that changes data needs an admin who also passed the second factor.
    /// </summary>
    public static IServiceCollection AddCamCareAuthorization(this IServiceCollection services)
    {
        services.AddAuthorization(options =>
        {
            options.AddPolicy(Policies.Customer, policy => policy.RequireRole(Roles.Customer));
            options.AddPolicy(Policies.Provider, policy => policy.RequireRole(Roles.Provider));
            options.AddPolicy(Policies.Admin, policy => policy.RequireRole(Roles.Admin));
            options.AddPolicy(Policies.AdminWithMfa, policy => policy.RequireRole(Roles.Admin).RequireClaim("amr", AuthMethods.Mfa));
            options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
        });
        return services;
    }
}
