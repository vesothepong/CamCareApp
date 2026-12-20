using System.Security.Cryptography;
using System.Text;
using CamCare.Application.Abstractions;
using CamCare.Application.Auth;
using CamCare.Application.Common;
using CamCare.Domain;
using CamCare.Domain.Auth;

namespace CamCare.Application.Features.Auth;

/// <summary>Sends an email. Development writes it to the log; with SMTP settings it goes out through Gmail or Brevo.</summary>
public interface IEmailSender
{
    Task SendAsync(string recipient, string subject, string body, CancellationToken cancellationToken);
}

/// <summary>An open password-reset code: only a keyed hash of the code is stored.</summary>
public sealed record ResetCode(Guid Id, string CodeHash, int Attempts, DateTimeOffset ExpiresAt);

/// <summary>Password-reset codes (the password_resets table).</summary>
public interface IPasswordResetStore
{
    Task AddAsync(Guid userId, string codeHash, DateTimeOffset expiresAt, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>The newest code that is not used, not expired and not locked.</summary>
    Task<ResetCode?> FindOpenAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken);

    Task RecordAttemptAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Marks the code used. False if it was used meanwhile, so one code resets the password only once.</summary>
    Task<bool> ConsumeAsync(Guid id, DateTimeOffset now, CancellationToken cancellationToken);

    Task<int> CountSinceAsync(Guid userId, DateTimeOffset since, CancellationToken cancellationToken);

    Task<DateTimeOffset?> LastCreatedAsync(Guid userId, CancellationToken cancellationToken);
}

public sealed record RegisterCommand(string Email, string Password, string DisplayName, string Phone, string? Language);

/// <summary>Creates a customer account with email and password and signs the person in. The phone number is required.</summary>
public sealed class RegisterHandler(
    IUserRepository users,
    IPasswordHasher passwords,
    SessionService sessions,
    IUnitOfWork unitOfWork,
    IAuditLog audit,
    IClock clock)
{
    public async Task<Result<SessionTokens>> HandleAsync(RegisterCommand command, CancellationToken cancellationToken)
    {
        var name = (command.DisplayName ?? string.Empty).Trim();
        if (name.Length is 0 or > 100)
        {
            return Result.Fail<SessionTokens>(ErrorKind.Validation, "user.name", "Enter your name (at most 100 characters).");
        }

        if (!User.IsValidEmail(command.Email ?? string.Empty))
        {
            return Result.Fail<SessionTokens>(ErrorKind.Validation, "user.email", "Enter a valid email address.");
        }

        var email = User.NormalizeEmail(command.Email!);
        var password = command.Password ?? string.Empty;
        if (PasswordPolicy.Check(password, email, PasswordPolicy.CustomerMinLength) is { } problem)
        {
            return Result.Fail<SessionTokens>(ErrorKind.Validation, "user.password", problem);
        }

        if (!PhoneNumber.TryParse(command.Phone, out var phone))
        {
            return Result.Fail<SessionTokens>(ErrorKind.Validation, "phone.invalid", "Enter a valid Cambodian phone number.");
        }

        if (await users.FindByEmailAsync(email, cancellationToken) is not null)
        {
            // Same work as creating an account, so the answer time does not tell which emails exist.
            passwords.VerifyDummy(password);
            return Result.Fail<SessionTokens>(ErrorKind.Conflict, "auth.email_taken", "An account with this email already exists. Sign in, or reset your password.");
        }

        if (await users.FindByPhoneAsync(phone.E164, cancellationToken) is not null)
        {
            return Result.Fail<SessionTokens>(ErrorKind.Conflict, "auth.phone_taken", "This phone number is already used by another account.");
        }

        var now = clock.UtcNow;
        var user = User.RegisterCustomer(email, passwords.Hash(password), name, phone, command.Language, now);
        await users.AddAsync(user, cancellationToken);
        var tokens = await sessions.StartAsync(user, [AuthMethods.Password], cancellationToken);
        await audit.RecordAsync(user.Id, "auth.registered", "user", user.Id, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Ok(tokens);
    }
}

public sealed record ForgotPasswordCommand(string Email);

public sealed record ResetCodeSent(int ExpiresInSeconds);

/// <summary>
/// Emails a 6-digit code to reset the password. The answer is the same whether or not the email has an account,
/// so the form cannot be used to find out who uses CamCare. Admin accounts are reset by another admin, not by email.
/// </summary>
public sealed class ForgotPasswordHandler(
    IUserRepository users,
    IPasswordResetStore resets,
    ISecretHasher hasher,
    ISecureRandom random,
    IEmailSender email,
    IAuditLog audit,
    IUnitOfWork unitOfWork,
    IClock clock)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(60);
    public const int HourlyLimit = 5;

    public async Task<Result<ResetCodeSent>> HandleAsync(ForgotPasswordCommand command, CancellationToken cancellationToken)
    {
        if (!User.IsValidEmail(command.Email ?? string.Empty))
        {
            return Result.Fail<ResetCodeSent>(ErrorKind.Validation, "user.email", "Enter a valid email address.");
        }

        var sent = Result.Ok(new ResetCodeSent((int)Lifetime.TotalSeconds));
        var now = clock.UtcNow;
        var user = await users.FindByEmailAsync(User.NormalizeEmail(command.Email!), cancellationToken);
        if (user is not { PasswordHash: not null, CanSignIn: true } || user.HasRole(UserRole.Admin))
        {
            return sent;
        }

        // Too soon or too many: answer the same, but send nothing, so the inbox cannot be flooded.
        if (await resets.LastCreatedAsync(user.Id, cancellationToken) is { } last && now - last < Cooldown)
        {
            return sent;
        }

        if (await resets.CountSinceAsync(user.Id, now.AddHours(-1), cancellationToken) >= HourlyLimit)
        {
            return sent;
        }

        var code = random.OtpCode();
        await resets.AddAsync(user.Id, Hash(hasher, user.Id, code), now + Lifetime, now, cancellationToken);
        await audit.RecordAsync(user.Id, "auth.password_reset_requested", "user", user.Id, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        await email.SendAsync(user.Email!, ResetEmail.Subject(user.Language, code), ResetEmail.Body(user.Language, user.DisplayName, code), cancellationToken);
        return sent;
    }

    internal static string Hash(ISecretHasher hasher, Guid userId, string code) => hasher.HashOtp("reset:" + userId.ToString("N"), code);
}

public sealed record ResetPasswordCommand(string Email, string Code, string NewPassword);

/// <summary>Checks the emailed code, sets the new password, ends every other session and signs the person in.</summary>
public sealed class ResetPasswordHandler(
    IUserRepository users,
    IPasswordResetStore resets,
    IRefreshTokenRepository tokens,
    ISecretHasher hasher,
    IPasswordHasher passwords,
    SessionService sessions,
    IUnitOfWork unitOfWork,
    IAuditLog audit,
    IClock clock)
{
    public const int MaxAttempts = 5;

    private static Result<SessionTokens> Invalid() =>
        Result.Fail<SessionTokens>(ErrorKind.Unauthorized, "reset.invalid", "The code is not correct or has expired. Ask for a new one.");

    public async Task<Result<SessionTokens>> HandleAsync(ResetPasswordCommand command, CancellationToken cancellationToken)
    {
        var code = (command.Code ?? string.Empty).Trim();
        if (!User.IsValidEmail(command.Email ?? string.Empty) || code.Length != 6 || code.Any(c => !char.IsAsciiDigit(c)))
        {
            return Invalid();
        }

        var email = User.NormalizeEmail(command.Email!);
        var password = command.NewPassword ?? string.Empty;
        if (PasswordPolicy.Check(password, email, PasswordPolicy.CustomerMinLength) is { } problem)
        {
            return Result.Fail<SessionTokens>(ErrorKind.Validation, "user.password", problem);
        }

        var now = clock.UtcNow;
        var user = await users.FindByEmailAsync(email, cancellationToken);
        if (user is not { PasswordHash: not null } || user.HasRole(UserRole.Admin))
        {
            return Invalid();
        }

        var open = await resets.FindOpenAsync(user.Id, now, cancellationToken);
        if (open is null)
        {
            return Invalid();
        }

        var candidate = ForgotPasswordHandler.Hash(hasher, user.Id, code);
        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(candidate), Encoding.UTF8.GetBytes(open.CodeHash)))
        {
            await resets.RecordAttemptAsync(open.Id, cancellationToken);
            return Invalid();
        }

        if (!await resets.ConsumeAsync(open.Id, now, cancellationToken))
        {
            return Invalid();
        }

        if (!user.CanSignIn)
        {
            return Result.Fail<SessionTokens>(ErrorKind.Forbidden, "auth.account_disabled", "This account cannot sign in.");
        }

        user.ChangePasswordHash(passwords.Hash(password), now);
        user.RecordLoginSuccess(now); // a forgotten password often comes after a lock-out: unlock it
        await tokens.RevokeAllForUserAsync(user.Id, now, cancellationToken);
        var session = await sessions.StartAsync(user, [AuthMethods.Password], cancellationToken);
        await audit.RecordAsync(user.Id, "auth.password_reset", "user", user.Id, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Ok(session);
    }
}

/// <summary>The password-reset email, in the person's language.</summary>
public static class ResetEmail
{
    public static string Subject(string language, string code) => language == "km"
        ? $"លេខកូដ CamCare របស់អ្នក: {code}"
        : $"Your CamCare code: {code}";

    public static string Body(string language, string name, string code) => language == "km"
        ? $"""
          សួស្តី {name},

          លេខកូដសម្រាប់ប្តូរពាក្យសម្ងាត់ CamCare របស់អ្នកគឺ {code}។
          វាប្រើបានរយៈពេល 15 នាទី។

          បើអ្នកមិនបានស្នើសុំទេ សូមកុំខ្វល់ ពាក្យសម្ងាត់របស់អ្នកនៅដដែល។

          CamCare
          """
        : $"""
          Hello {name},

          Your code to reset your CamCare password is {code}.
          It works for 15 minutes.

          If you did not ask for it, you can ignore this email: your password stays the same.

          CamCare
          """;
}
