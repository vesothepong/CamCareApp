using System.Security.Claims;
using CamCare.Application.Abstractions;
using CamCare.Domain;
using Microsoft.Extensions.Caching.Memory;

namespace CamCare.Api.Infrastructure;

/// <summary>
/// Stops a suspended or deleted account at once instead of when its access token runs out (up to 15 minutes).
/// Every signed-in request looks up the account's status, remembered for 30 seconds so it costs little.
/// An account the database does not know is left to the normal checks (test tokens, admin seeding).
/// </summary>
public static class AccountStatusCheck
{
    public static readonly TimeSpan Remember = TimeSpan.FromSeconds(30);

    public static IApplicationBuilder UseAccountStatusCheck(this IApplicationBuilder app) => app.Use(async (context, next) =>
    {
        var principal = context.User;
        if (principal.Identity?.IsAuthenticated == true
            && Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier) ?? principal.FindFirstValue("sub"), out var userId))
        {
            var cache = context.RequestServices.GetRequiredService<IMemoryCache>();
            var status = await cache.GetOrCreateAsync(("account-status", userId), async entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = Remember;
                var users = context.RequestServices.GetRequiredService<IUserRepository>();
                return (await users.FindByIdAsync(userId, context.RequestAborted))?.Status;
            });

            if (status is UserStatus.Suspended or UserStatus.Deleted)
            {
                await Results.Problem(
                    statusCode: StatusCodes.Status401Unauthorized,
                    title: status == UserStatus.Deleted ? "This account was deleted." : "This account is suspended. Contact CamCare support.",
                    extensions: new Dictionary<string, object?> { ["code"] = status == UserStatus.Deleted ? "auth.account_deleted" : "auth.account_suspended" })
                    .ExecuteAsync(context);
                return;
            }
        }

        await next();
    });
}

/// <summary>The cache the check above reads, so handlers can drop an entry when an account's status changes.</summary>
public sealed class MemoryAccountStatusCache(IMemoryCache cache) : IAccountStatusCache
{
    public void Forget(Guid userId) => cache.Remove(("account-status", userId));
}
