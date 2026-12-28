using CamCare.Application.Abstractions;
using CamCare.Application.Auth;
using CamCare.Application.Common;
using CamCare.Domain;
using CamCare.Domain.Auth;

namespace CamCare.Application.Features.Auth;

public sealed record PasswordLoginCommand(string Email, string Password, string? TotpCode);

/// <summary>Sign-in for back-office accounts: email and password, then an authenticator code once the account has one.</summary>
public sealed class PasswordLoginHandler(
    IUserRepository users,
    IPasswordHasher passwords,
    ITotpSecretProtector protector,
    SessionService sessions,
    IUnitOfWork unitOfWork,
    IAuditLog audit,
    IClock clock)
{
    private static Result<SessionTokens> Invalid() =>
        Result.Fail<SessionTokens>(ErrorKind.Unauthorized, "auth.invalid_credentials", "The email or password is not correct.");

    public async Task<Result<SessionTokens>> HandleAsync(PasswordLoginCommand command, CancellationToken cancellationToken)
    {
        var email = (command.Email ?? string.Empty).Trim().ToLowerInvariant();
        var password = command.Password ?? string.Empty;
        if (password.Length is 0 or > PasswordPolicy.MaxLength)
        {
            return Invalid();
        }

        var now = clock.UtcNow;
        var user = await users.FindByEmailAsync(email, cancellationToken);
        if (user?.PasswordHash is null)
        {
            passwords.VerifyDummy(password);
            return Invalid();
        }

        if (user.IsLocked(now))
        {
            return Result.Fail<SessionTokens>(ErrorKind.TooManyRequests, "auth.locked", "Too many failed attempts. Try again later.");
        }

        if (!passwords.Verify(password, user.PasswordHash, out var needsRehash) || !user.CanSignIn)
        {
            user.RecordLoginFailure(now);
            await audit.RecordAsync(user.Id, "auth.login_failed", "user", user.Id, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return Invalid();
        }

        var methods = new List<string> { AuthMethods.Password };
        if (user.TotpEnabled)
        {
            if (string.IsNullOrWhiteSpace(command.TotpCode))
            {
                return Result.Fail<SessionTokens>(ErrorKind.Unauthorized, "auth.mfa_required", "Enter the code from your authenticator app.");
            }

            var secret = protector.Unprotect(user.TotpSecretProtected!);
            if (!Totp.TryVerify(secret, command.TotpCode.Trim(), now, out var step) || !user.TryUseTotpStep(step, now))
            {
                user.RecordLoginFailure(now);
                await audit.RecordAsync(user.Id, "auth.mfa_failed", "user", user.Id, cancellationToken);
                await unitOfWork.SaveChangesAsync(cancellationToken);
                return Invalid();
            }

            methods.Add(AuthMethods.Mfa);
        }

        if (needsRehash)
        {
            user.ChangePasswordHash(passwords.Hash(password), now);
        }

        user.RecordLoginSuccess(now);
        var tokens = await sessions.StartAsync(user, methods, cancellationToken);
        await audit.RecordAsync(user.Id, "auth.signed_in", "user", user.Id, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Ok(tokens);
    }
}

public sealed record RefreshCommand(string RefreshToken);

/// <summary>Swaps a refresh token for a new pair. Showing an old token again revokes the whole session family.</summary>
public sealed class RefreshHandler(
    IRefreshTokenRepository tokens,
    IUserRepository users,
    ISecretHasher hasher,
    SessionService sessions,
    IUnitOfWork unitOfWork,
    IAuditLog audit,
    IClock clock)
{
    private static Result<SessionTokens> Invalid() =>
        Result.Fail<SessionTokens>(ErrorKind.Unauthorized, "session.invalid", "Sign in again.");

    public async Task<Result<SessionTokens>> HandleAsync(RefreshCommand command, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(command.RefreshToken) || command.RefreshToken.Length > 200)
        {
            return Invalid();
        }

        var now = clock.UtcNow;
        var existing = await tokens.FindByHashAsync(hasher.HashRefreshToken(command.RefreshToken), cancellationToken);
        if (existing is null)
        {
            return Invalid();
        }

        // Only while the session goes on: after signing out, its newest token is revoked too.
        var again = existing.WasJustReplaced(now) && await tokens.HasLiveTokenAsync(existing.FamilyId, now, cancellationToken);
        if (existing.IsRevoked && !again)
        {
            // A used token came back: the token was copied. End every session that descends from it.
            await tokens.RevokeFamilyAsync(existing.FamilyId, now, cancellationToken);
            await audit.RecordAsync(existing.UserId, "auth.refresh_reuse_detected", "user", existing.UserId, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return Result.Fail<SessionTokens>(ErrorKind.Unauthorized, "session.reuse_detected", "Sign in again.");
        }

        var user = await users.FindByIdAsync(existing.UserId, cancellationToken);
        if (existing.IsExpired(now) || user is null || !user.CanSignIn)
        {
            await tokens.RevokeFamilyAsync(existing.FamilyId, now, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return Invalid();
        }

        var next = again ? await sessions.ContinueAsync(existing, user, cancellationToken) : await sessions.RotateAsync(existing, user, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Ok(next);
    }
}

public sealed record LogoutCommand(string RefreshToken);

public sealed class LogoutHandler(IRefreshTokenRepository tokens, ISecretHasher hasher, IUnitOfWork unitOfWork, IClock clock)
{
    /// <summary>Ends the session that owns this refresh token. An unknown token is ignored, so the answer reveals nothing.</summary>
    public async Task HandleAsync(LogoutCommand command, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(command.RefreshToken) || command.RefreshToken.Length > 200)
        {
            return;
        }

        var existing = await tokens.FindByHashAsync(hasher.HashRefreshToken(command.RefreshToken), cancellationToken);
        if (existing is null)
        {
            return;
        }

        await tokens.RevokeFamilyAsync(existing.FamilyId, clock.UtcNow, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}

public sealed class LogoutAllHandler(ICurrentUser user, IRefreshTokenRepository tokens, IUnitOfWork unitOfWork, IClock clock)
{
    public async Task<Result<bool>> HandleAsync(CancellationToken cancellationToken)
    {
        if (user.UserId is not { } id)
        {
            return Result.Fail<bool>(ErrorKind.Unauthorized, "auth.required", "Sign in first.");
        }

        await tokens.RevokeAllForUserAsync(id, clock.UtcNow, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Ok(true);
    }
}

public sealed record MeView(Guid Id, string DisplayName, string? Phone, string? Email, IReadOnlyList<string> Roles, string Language, bool MfaEnabled);

public sealed record UpdateMeCommand(string? DisplayName, string? Language, string? Phone = null);

/// <summary>A signed-in person changes their own name or language, for example right after their first sign-in.</summary>
public sealed class UpdateMeHandler(ICurrentUser current, IUserRepository users, IUnitOfWork unitOfWork, IClock clock)
{
    public async Task<Result<MeView>> HandleAsync(UpdateMeCommand command, CancellationToken cancellationToken)
    {
        if (current.UserId is not { } id || await users.FindByIdAsync(id, cancellationToken) is not { CanSignIn: true } user)
        {
            return Result.Fail<MeView>(ErrorKind.Unauthorized, "auth.required", "Sign in first.");
        }

        if (command.Phone is not null)
        {
            if (!PhoneNumber.TryParse(command.Phone, out var phone))
            {
                return Result.Fail<MeView>(ErrorKind.Validation, "phone.invalid", "Enter a valid Cambodian phone number.");
            }

            if (await users.FindByPhoneAsync(phone.E164, cancellationToken) is { } other && other.Id != user.Id)
            {
                return Result.Fail<MeView>(ErrorKind.Conflict, "auth.phone_taken", "This phone number is already used by another account.");
            }

            user.ChangePhone(phone, clock.UtcNow);
        }

        user.UpdateProfile(command.DisplayName, command.Language, clock.UtcNow);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Ok(new MeView(user.Id, user.DisplayName, user.Phone, user.Email, user.Roles.Select(Roles.Name).ToList(), user.Language, user.TotpEnabled));
    }
}

public sealed class MeHandler(ICurrentUser current, IUserRepository users)
{
    public async Task<Result<MeView>> HandleAsync(CancellationToken cancellationToken)
    {
        if (current.UserId is not { } id)
        {
            return Result.Fail<MeView>(ErrorKind.Unauthorized, "auth.required", "Sign in first.");
        }

        var user = await users.FindByIdAsync(id, cancellationToken);
        if (user is null || !user.CanSignIn)
        {
            return Result.Fail<MeView>(ErrorKind.Unauthorized, "auth.required", "Sign in first.");
        }

        return Result.Ok(new MeView(user.Id, user.DisplayName, user.Phone, user.Email, user.Roles.Select(Roles.Name).ToList(), user.Language, user.TotpEnabled));
    }
}
