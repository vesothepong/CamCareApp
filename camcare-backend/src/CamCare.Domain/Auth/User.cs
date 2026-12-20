using CamCare.Domain.Common;

namespace CamCare.Domain.Auth;

/// <summary>An account. It can hold several roles. Sign-in details (one-time code, password, authenticator) live here too.</summary>
public sealed class User : Entity
{
    public const int MaxFailedLogins = 5;
    public static readonly TimeSpan LockDuration = TimeSpan.FromMinutes(15);

    private readonly List<UserRoleLink> _roles = [];

    private User()
    {
    }

    public string? Phone { get; private set; }
    public string? Email { get; private set; }
    public string? PasswordHash { get; private set; }
    public string DisplayName { get; private set; } = null!;
    public string Language { get; private set; } = "km";
    public UserStatus Status { get; private set; } = UserStatus.Active;
    public DateTimeOffset? PhoneVerifiedAt { get; private set; }
    public int FailedLoginCount { get; private set; }
    public DateTimeOffset? LockedUntil { get; private set; }
    public string? TotpSecretProtected { get; private set; }
    public DateTimeOffset? TotpEnabledAt { get; private set; }
    public long? TotpLastStep { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public IReadOnlyCollection<UserRoleLink> RoleLinks => _roles;

    public IEnumerable<UserRole> Roles => _roles.Select(r => r.Role);

    public bool CanSignIn => Status == UserStatus.Active;

    public bool HasRole(UserRole role) => _roles.Any(r => r.Role == role);

    public bool TotpEnabled => TotpEnabledAt is not null;

    /// <summary>A new customer who proved ownership of a phone number with a one-time code.</summary>
    public static User RegisterWithPhone(PhoneNumber phone, string displayName, DateTimeOffset now)
    {
        var user = new User
        {
            Phone = phone.E164,
            DisplayName = CleanName(displayName),
            PhoneVerifiedAt = now,
            CreatedAt = now,
            UpdatedAt = now,
        };
        user.AddRole(UserRole.Customer);
        return user;
    }

    /// <summary>
    /// A customer who signs up with email and password. The phone number is required so providers can call about a job,
    /// but it is not checked with a code. Providers start the same way and apply on the website.
    /// </summary>
    public static User RegisterCustomer(string email, string passwordHash, string displayName, PhoneNumber phone, string? language, DateTimeOffset now)
    {
        var user = new User
        {
            Email = NormalizeEmail(email),
            PasswordHash = passwordHash,
            Phone = phone.E164,
            DisplayName = CleanName(displayName),
            Language = language is "en" ? "en" : "km",
            CreatedAt = now,
            UpdatedAt = now,
        };
        user.AddRole(UserRole.Customer);
        return user;
    }

    public const int MaxEmailLength = 254;

    /// <summary>Lower case without spaces around it, as emails are stored; throws when it is clearly not an email address.</summary>
    public static string NormalizeEmail(string email)
    {
        var e = (email ?? string.Empty).Trim().ToLowerInvariant();
        return IsValidEmail(e) ? e : throw new DomainException("user.email", "Give a valid email address.");
    }

    /// <summary>Something@something.something, no spaces, at most 254 characters. Whether it exists is not checked.</summary>
    public static bool IsValidEmail(string email)
    {
        var e = (email ?? string.Empty).Trim();
        if (e.Length is < 6 or > MaxEmailLength || e.Any(char.IsWhiteSpace))
        {
            return false;
        }

        var at = e.IndexOf('@', StringComparison.Ordinal);
        if (at < 1 || at != e.LastIndexOf('@'))
        {
            return false;
        }

        var domain = e[(at + 1)..];
        var dot = domain.LastIndexOf('.');
        return dot > 0 && dot < domain.Length - 2 && !domain.StartsWith('-') && !domain.Contains("..", StringComparison.Ordinal);
    }

    /// <summary>The person changes the phone number on their profile. It is shown to the provider of their bookings.</summary>
    public void ChangePhone(PhoneNumber phone, DateTimeOffset now)
    {
        if (Phone != phone.E164)
        {
            Phone = phone.E164;
            PhoneVerifiedAt = null;
        }

        UpdatedAt = now;
    }

    /// <summary>A back-office account that signs in with email and password, then an authenticator code.</summary>
    public static User RegisterAdmin(string email, string passwordHash, string displayName, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(email) || !email.Contains('@', StringComparison.Ordinal))
        {
            throw new DomainException("user.email", "Give a valid email address.");
        }

        var user = new User
        {
            Email = email.Trim().ToLowerInvariant(),
            PasswordHash = passwordHash,
            DisplayName = CleanName(displayName),
            Language = "en",
            CreatedAt = now,
            UpdatedAt = now,
        };
        user.AddRole(UserRole.Admin);
        return user;
    }

    public void AddRole(UserRole role)
    {
        if (!HasRole(role))
        {
            _roles.Add(new UserRoleLink { UserId = Id, Role = role });
        }
    }

    /// <summary>The person changes their own name or app language (en or km). Null leaves a value as it is.</summary>
    public void UpdateProfile(string? displayName, string? language, DateTimeOffset now)
    {
        if (displayName is not null)
        {
            DisplayName = CleanName(displayName);
        }

        if (language is not null)
        {
            Language = language is "en" or "km" ? language : throw new DomainException("user.language", "Choose English (en) or Khmer (km).");
        }

        UpdatedAt = now;
    }

    public void Suspend(DateTimeOffset now)
    {
        Status = UserStatus.Suspended;
        UpdatedAt = now;
    }

    public void Reinstate(DateTimeOffset now)
    {
        Status = UserStatus.Active;
        UpdatedAt = now;
    }

    public bool IsLocked(DateTimeOffset now) => LockedUntil is { } until && until > now;

    public void RecordLoginFailure(DateTimeOffset now)
    {
        FailedLoginCount++;
        if (FailedLoginCount >= MaxFailedLogins)
        {
            LockedUntil = now + LockDuration;
            FailedLoginCount = 0;
        }

        UpdatedAt = now;
    }

    public void RecordLoginSuccess(DateTimeOffset now)
    {
        FailedLoginCount = 0;
        LockedUntil = null;
        UpdatedAt = now;
    }

    public void ChangePasswordHash(string passwordHash, DateTimeOffset now)
    {
        PasswordHash = passwordHash;
        UpdatedAt = now;
    }

    /// <summary>Stores a new authenticator secret. It is not active until the person proves they can generate a code.</summary>
    public void BeginTotpEnrollment(string protectedSecret, DateTimeOffset now)
    {
        TotpSecretProtected = protectedSecret;
        TotpEnabledAt = null;
        TotpLastStep = null;
        UpdatedAt = now;
    }

    public void ConfirmTotp(long step, DateTimeOffset now)
    {
        if (TotpSecretProtected is null)
        {
            throw new DomainException("mfa.not_started", "Start the authenticator setup first.");
        }

        TotpEnabledAt = now;
        TotpLastStep = step;
        UpdatedAt = now;
    }

    /// <summary>A code can be used once: a step at or before the last accepted step is a replay.</summary>
    public bool TryUseTotpStep(long step, DateTimeOffset now)
    {
        if (TotpLastStep is { } last && step <= last)
        {
            return false;
        }

        TotpLastStep = step;
        UpdatedAt = now;
        return true;
    }

    private static string CleanName(string name)
    {
        var clean = name?.Trim();
        if (string.IsNullOrEmpty(clean))
        {
            throw new DomainException("user.name", "A name is required.");
        }

        return clean.Length > 100 ? clean[..100] : clean;
    }
}
