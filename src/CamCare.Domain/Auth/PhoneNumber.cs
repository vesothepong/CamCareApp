namespace CamCare.Domain.Auth;

/// <summary>A Cambodian mobile number in international form, for example +85512345678.</summary>
public readonly record struct PhoneNumber
{
    private PhoneNumber(string e164) => E164 = e164;

    public string E164 { get; }

    /// <summary>Accepts +855 12 345 678, 855 12345678 and 012 345 678. Anything else is refused.</summary>
    public static bool TryParse(string? raw, out PhoneNumber phone)
    {
        phone = default;
        if (string.IsNullOrWhiteSpace(raw) || raw.Length > 25)
        {
            return false;
        }

        if (raw.Any(c => !(char.IsAsciiDigit(c) || c is ' ' or '+' or '-' or '(' or ')' or '.')))
        {
            return false;
        }

        var digits = new string(raw.Where(char.IsAsciiDigit).ToArray());
        string national;
        if (raw.TrimStart().StartsWith('+'))
        {
            if (!digits.StartsWith("855", StringComparison.Ordinal))
            {
                return false;
            }

            national = digits[3..];
        }
        else if (digits.StartsWith("855", StringComparison.Ordinal))
        {
            national = digits[3..];
        }
        else if (digits.StartsWith('0'))
        {
            national = digits[1..];
        }
        else
        {
            return false;
        }

        // Cambodian mobile numbers have 8 or 9 digits after the country code and never start with 0.
        if (national.Length is < 8 or > 9 || national[0] == '0')
        {
            return false;
        }

        phone = new PhoneNumber("+855" + national);
        return true;
    }

    public override string ToString() => E164;
}
