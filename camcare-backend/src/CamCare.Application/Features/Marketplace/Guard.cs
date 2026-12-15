using CamCare.Application.Abstractions;
using CamCare.Application.Common;
using CamCare.Domain;
using CamCare.Domain.Auth;

namespace CamCare.Application.Features.Marketplace;

/// <summary>Shared checks of who is acting. Each returns a failure, or null when the check passes.</summary>
internal static class Guard
{
    public static Failure? SignedIn(ICurrentUser user, out Guid userId)
    {
        userId = user.UserId ?? Guid.Empty;
        return user.UserId is null ? new Failure(ErrorKind.Unauthorized, "auth.required", "Sign in first.") : null;
    }

    public static Failure? AdminWithMfa(ICurrentUser user, out Guid adminId)
    {
        adminId = user.UserId ?? Guid.Empty;
        return user.UserId is null || !user.IsInRole(Roles.Admin) || !user.HasAuthMethod(AuthMethods.Mfa)
            ? new Failure(ErrorKind.Forbidden, "auth.admin_mfa_required", "An admin signed in with a second factor is required.")
            : null;
    }

    /// <summary>A signed-in provider whose application is verified, so they can run their business on the platform (BR-01).</summary>
    public static async Task<(Failure? Failure, Guid ProviderId)> VerifiedProviderAsync(ICurrentUser user, IProviderDirectory directory, CancellationToken cancellationToken)
    {
        if (user.UserId is not { } id || !user.IsInRole(Roles.Provider))
        {
            return (new Failure(ErrorKind.Forbidden, "auth.provider_required", "Only providers can do this."), Guid.Empty);
        }

        var status = await directory.GetStatusAsync(id, cancellationToken);
        return status == ProviderStatus.Verified
            ? (null, id)
            : (new Failure(ErrorKind.Forbidden, "provider.not_verified", "Your provider account is not verified yet."), id);
    }

    public static Result<T> Fail<T>(Failure failure) => Result.Fail<T>(failure.Kind, failure.Code, failure.Message);

    public static Result<T> NotFound<T>(string what) => Result.Fail<T>(ErrorKind.NotFound, what + ".not_found", $"That {what} does not exist.");
}
