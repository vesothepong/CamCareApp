using CamCare.Application.Abstractions;
using CamCare.Application.Auth;
using CamCare.Application.Common;
using CamCare.Domain.Auth;

namespace CamCare.Application.Features.Auth;

public sealed record RequestOtpCommand(string Phone);

public sealed record OtpRequested(int ExpiresInSeconds);

/// <summary>Sends a one-time code. The answer is the same whether or not the phone already has an account.</summary>
public sealed class RequestOtpHandler(
    IOtpRepository otps,
    ISecretHasher hasher,
    ISecureRandom random,
    IOtpSender sender,
    IUnitOfWork unitOfWork,
    IClock clock)
{
    public static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(60);
    public const int HourlyLimit = 5;

    public async Task<Result<OtpRequested>> HandleAsync(RequestOtpCommand command, CancellationToken cancellationToken)
    {
        if (!PhoneNumber.TryParse(command.Phone, out var phone))
        {
            return Result.Fail<OtpRequested>(ErrorKind.Validation, "phone.invalid", "Enter a valid Cambodian phone number.");
        }

        var now = clock.UtcNow;
        var last = await otps.LastCreatedAsync(phone.E164, cancellationToken);
        if (last is { } lastTime && now - lastTime < Cooldown)
        {
            return Result.Fail<OtpRequested>(ErrorKind.TooManyRequests, "otp.too_soon", "Wait a minute before asking for another code.");
        }

        if (await otps.CountSinceAsync(phone.E164, now.AddHours(-1), cancellationToken) >= HourlyLimit)
        {
            return Result.Fail<OtpRequested>(ErrorKind.TooManyRequests, "otp.limit", "Too many codes were requested. Try again later.");
        }

        var code = random.OtpCode();
        var challenge = OtpChallenge.Create(phone, hasher.HashOtp(phone.E164, code), now);
        await otps.AddAsync(challenge, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        // The code is sent only after it is stored, so a code that cannot be checked is never delivered.
        await sender.SendAsync(phone, code, cancellationToken);
        return Result.Ok(new OtpRequested((int)OtpChallenge.Lifetime.TotalSeconds));
    }
}

public sealed record VerifyOtpCommand(string Phone, string Code, string? DisplayName);

public sealed record SignedIn(SessionTokens Tokens, bool IsNewUser);

/// <summary>Checks the code, creates the account on first use, and starts a session.</summary>
public sealed class VerifyOtpHandler(
    IUserRepository users,
    IOtpRepository otps,
    ISecretHasher hasher,
    SessionService sessions,
    IUnitOfWork unitOfWork,
    IAuditLog audit,
    IClock clock)
{
    private static readonly Failure Invalid = new(ErrorKind.Unauthorized, "otp.invalid", "The code is not correct or has expired.");

    public async Task<Result<SignedIn>> HandleAsync(VerifyOtpCommand command, CancellationToken cancellationToken)
    {
        if (!PhoneNumber.TryParse(command.Phone, out var phone) || command.Code is not { Length: 6 } || command.Code.Any(c => !char.IsAsciiDigit(c)))
        {
            return Fail();
        }

        var now = clock.UtcNow;
        var challenge = await otps.FindOpenAsync(phone.E164, now, cancellationToken);
        if (challenge is null)
        {
            return Fail();
        }

        var outcome = challenge.Verify(hasher.HashOtp(phone.E164, command.Code), now);
        if (outcome != OtpCheck.Ok)
        {
            // Save the attempt count even though the answer is a failure, so guessing cannot continue forever.
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return Fail();
        }

        var user = await users.FindByPhoneAsync(phone.E164, cancellationToken);
        var isNew = user is null;
        if (user is null)
        {
            var name = string.IsNullOrWhiteSpace(command.DisplayName) ? "Customer " + phone.E164[^4..] : command.DisplayName;
            user = User.RegisterWithPhone(phone, name, now);
            await users.AddAsync(user, cancellationToken);
        }
        else if (!user.CanSignIn)
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return Result.Fail<SignedIn>(ErrorKind.Forbidden, "auth.account_disabled", "This account cannot sign in.");
        }

        var tokens = await sessions.StartAsync(user, [AuthMethods.Otp], cancellationToken);
        await audit.RecordAsync(user.Id, isNew ? "auth.registered" : "auth.signed_in", "user", user.Id, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Ok(new SignedIn(tokens, isNew));
    }

    private static Result<SignedIn> Fail() => Result.Fail<SignedIn>(Invalid.Kind, Invalid.Code, Invalid.Message);
}
