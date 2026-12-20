namespace CamCare.Domain.Auth;

/// <summary>
/// Rules for passwords. Admin accounts need 12 characters (they also use an authenticator); customers and providers,
/// who sign in with email and password, need 8.
/// </summary>
public static class PasswordPolicy
{
    public const int MinLength = 12;
    public const int CustomerMinLength = 8;
    public const int MaxLength = 128;

    /// <summary>Returns a message that tells the person what to fix, or null if the password is acceptable.</summary>
    public static string? Check(string password, string email, int minLength = MinLength)
    {
        if (password.Length < minLength)
        {
            return $"Use at least {minLength} characters.";
        }

        if (password.Length > MaxLength)
        {
            return $"Use at most {MaxLength} characters.";
        }

        if (password.Distinct().Count() < 5)
        {
            return "Use more different characters.";
        }

        // Any word of four or more letters from the email name, in any order, makes the password easy to guess.
        var words = email.Split('@')[0].Split(['.', '-', '_', '+'], StringSplitOptions.RemoveEmptyEntries);
        var found = words.FirstOrDefault(word => word.Length >= 4 && password.Contains(word, StringComparison.OrdinalIgnoreCase));
        if (found is not null)
        {
            return $"Do not include \"{found}\" from the email address in the password, in any capitals.";
        }

        return null;
    }
}
