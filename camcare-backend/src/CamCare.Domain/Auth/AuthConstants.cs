namespace CamCare.Domain.Auth;

/// <summary>Role names as they appear in access tokens.</summary>
public static class Roles
{
    public const string Customer = "customer";
    public const string Provider = "provider";
    public const string Admin = "admin";

    public static string Name(UserRole role) => role switch
    {
        UserRole.Customer => Customer,
        UserRole.Provider => Provider,
        UserRole.Admin => Admin,
        _ => throw new ArgumentOutOfRangeException(nameof(role)),
    };
}

/// <summary>How a person proved who they are in this session (the "amr" claim).</summary>
public static class AuthMethods
{
    public const string Otp = "otp";
    public const string Password = "pwd";
    public const string Mfa = "mfa";
}

/// <summary>Authorization policy names.</summary>
public static class Policies
{
    public const string Customer = "customer";
    public const string Provider = "provider";
    public const string Admin = "admin";
    public const string AdminWithMfa = "admin-with-mfa";
}
