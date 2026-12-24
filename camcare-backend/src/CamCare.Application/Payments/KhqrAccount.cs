using System.Globalization;
using CamCare.Application.Common;

namespace CamCare.Application.Payments;

/// <summary>Whose account a personal KHQR code pays into, read from the code's text.</summary>
/// <param name="Number">The account number when the code has one, otherwise the Bakong ID.</param>
/// <param name="Payload">The code itself, exactly as scanned, to be shown and scanned again.</param>
public sealed record KhqrAccount(string BankName, string AccountName, string Number, string Payload)
{
    public const int MaxLength = 512;

    /// <summary>
    /// Reads a KHQR someone shares to receive money. It must be a reusable code: one with an amount or an expiry is
    /// for a single payment, so it is refused.
    /// </summary>
    /// <param name="prefix">Starts the error code: "refund" gives refund.khqr.</param>
    public static (Failure? Problem, KhqrAccount? Account) Read(string prefix, string text)
    {
        var payload = text.Trim();
        if (payload.Length > MaxLength || !payload.StartsWith("000201", StringComparison.Ordinal) || !Khqr.HasValidCrc(Checkable(payload)))
        {
            return Refuse("That isn't a KHQR code. In your bank app, open the QR you use to receive money and save it.");
        }

        var fields = Fields(payload);
        // 99 holds when the code was made (00), which reusable codes from Bakong have too, and when it expires (01).
        var expires = fields.TryGetValue("99", out var times) && Fields(times).ContainsKey("01");
        if (fields.GetValueOrDefault("01") == "12" || HasAmount(fields) || expires)
        {
            return Refuse("That KHQR has a fixed amount or expires. Use your own receive QR, without an amount.");
        }

        // 29 is a person's account (its 01 is the account number); 30 is a shop's (its 01 is only a merchant number).
        var person = fields.TryGetValue("29", out var inner);
        if (!person && !fields.TryGetValue("30", out inner))
        {
            return Refuse("That KHQR has no account CamCare can read. Try another QR, or type the account.");
        }

        var account = Fields(inner!);
        var bakongId = account.GetValueOrDefault("00", string.Empty).Trim();
        var name = fields.GetValueOrDefault("59", string.Empty).Trim();
        if (!bakongId.Contains('@', StringComparison.Ordinal) || name.Length is < 2 or > 150)
        {
            return Refuse("That KHQR has no account CamCare can read. Try another QR, or type the account.");
        }

        // Some banks put a riel and a dollar account here ("111-222"). That is not one number, so the Bakong ID is used.
        var number = person ? account.GetValueOrDefault("01", string.Empty).Replace(" ", string.Empty, StringComparison.Ordinal) : string.Empty;
        if (!number.All(char.IsAsciiLetterOrDigit))
        {
            number = string.Empty;
        }

        var bank = account.GetValueOrDefault("02", string.Empty).Trim();
        return (null, new KhqrAccount(bank.Length is < 2 or > 60 ? "Bakong" : bank, name, number.Length is < 6 or > 30 ? bakongId : number, payload));

        (Failure?, KhqrAccount?) Refuse(string message) => (new Failure(ErrorKind.Validation, prefix + ".khqr", message), null);
    }

    // Some banks write the check digits in small letters.
    private static string Checkable(string payload) => payload.Length < 4 ? payload : payload[..^4] + payload[^4..].ToUpperInvariant();

    private static bool HasAmount(Dictionary<string, string> fields) =>
        fields.TryGetValue("54", out var text) && !(decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount) && amount == 0);

    /// <summary>The fields up to the first one that can't be read: unlike <see cref="Khqr.Parse"/>, a stranger's code never throws.</summary>
    internal static Dictionary<string, string> Fields(string text)
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        var i = 0;
        while (i + 4 <= text.Length
            && int.TryParse(text.AsSpan(i + 2, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var length)
            && i + 4 + length <= text.Length)
        {
            fields[text.Substring(i, 2)] = text.Substring(i + 4, length);
            i += 4 + length;
        }

        return fields;
    }
}
