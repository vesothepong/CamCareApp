using CamCare.Application.Abstractions;
using CamCare.Application.Auth;
using CamCare.Application.Common;
using CamCare.Domain.Auth;

namespace CamCare.Application.Features.Auth;

public sealed record TotpEnrollment(string SecretBase32, string OtpAuthUri);

/// <summary>Starts the authenticator setup for a signed-in admin. The secret is shown once and stored protected.</summary>
public sealed class BeginTotpEnrollmentHandler(ICurrentUser current, IUserRepository users, ISecureRandom random, ITotpSecretProtector protector, IUnitOfWork unitOfWork, IClock clock)
{
    public async Task<Result<TotpEnrollment>> HandleAsync(CancellationToken cancellationToken)
    {
        if (current.UserId is not { } id || !current.IsInRole(Roles.Admin))
        {
            return Result.Fail<TotpEnrollment>(ErrorKind.Forbidden, "auth.forbidden", "Only admins set up an authenticator.");
        }

        var user = await users.FindByIdAsync(id, cancellationToken);
        if (user is null)
        {
            return Result.Fail<TotpEnrollment>(ErrorKind.Unauthorized, "auth.required", "Sign in first.");
        }

        if (user.TotpEnabled)
        {
            return Result.Fail<TotpEnrollment>(ErrorKind.Conflict, "mfa.already_enabled", "An authenticator is already set up. Ask another admin to reset it.");
        }

        var secret = random.Bytes(20);
        user.BeginTotpEnrollment(protector.Protect(secret), clock.UtcNow);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Ok(new TotpEnrollment(Base32.Encode(secret), Totp.OtpAuthUri("CamCare", user.Email ?? user.DisplayName, secret)));
    }
}

public sealed record ConfirmTotpCommand(string Code);

public sealed class ConfirmTotpHandler(ICurrentUser current, IUserRepository users, ITotpSecretProtector protector, IAuditLog audit, IUnitOfWork unitOfWork, IClock clock)
{
    public async Task<Result<bool>> HandleAsync(ConfirmTotpCommand command, CancellationToken cancellationToken)
    {
        if (current.UserId is not { } id || !current.IsInRole(Roles.Admin))
        {
            return Result.Fail<bool>(ErrorKind.Forbidden, "auth.forbidden", "Only admins set up an authenticator.");
        }

        var user = await users.FindByIdAsync(id, cancellationToken);
        if (user?.TotpSecretProtected is null || user.TotpEnabled)
        {
            return Result.Fail<bool>(ErrorKind.Validation, "mfa.not_started", "Start the authenticator setup first.");
        }

        var now = clock.UtcNow;
        if (!Totp.TryVerify(protector.Unprotect(user.TotpSecretProtected), command.Code?.Trim() ?? string.Empty, now, out var step))
        {
            return Result.Fail<bool>(ErrorKind.Validation, "mfa.code_wrong", "That code is not correct. Check the time on your phone and try again.");
        }

        user.ConfirmTotp(step, now);
        await audit.RecordAsync(user.Id, "mfa.enabled", "user", user.Id, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Ok(true);
    }
}
