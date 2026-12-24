using System.Globalization;
using System.Text;

namespace CamCare.Application.Payments;

/// <summary>
/// A KHQR staff scan to send money to a customer or provider, with the exact amount inside, so nobody types it.
/// Built from the person's own KHQR, or from a Bakong ID they typed. A plain account number can't be made into one.
/// </summary>
public static class KhqrTransfer
{
    /// <summary>How long a code works. A new one is made every hour, so the picture doesn't change while it is being scanned.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);

    /// <returns>The code, or null when the account has neither a KHQR nor a Bakong ID.</returns>
    public static string? For(string? khqr, string accountName, string accountNumber, decimal amount, string currency, DateTimeOffset now)
    {
        var account = AccountField(khqr, accountNumber);
        var name = Plain(accountName, 25);
        var text = Khqr.FormatAmount(amount, currency);
        if (account is null || name.Length == 0 || currency is not ("USD" or "KHR") || text.Length > 13
            || decimal.Parse(text, CultureInfo.InvariantCulture) != amount || amount <= 0)
        {
            return null;
        }

        var from = new DateTimeOffset(now.UtcTicks - (now.UtcTicks % TimeSpan.TicksPerHour), TimeSpan.Zero);
        var original = khqr is null ? [] : KhqrAccount.Fields(khqr);
        var body = new StringBuilder()
            .Append(Khqr.Field("00", "01"))
            .Append(Khqr.Field("01", "12")) // for one payment: it has an amount and expires
            .Append(account)
            .Append(Khqr.Field("52", original.GetValueOrDefault("52", "5999")))
            .Append(Khqr.Field("53", Khqr.CurrencyCode(currency)))
            .Append(Khqr.Field("54", text))
            .Append(Khqr.Field("58", "KH"))
            .Append(Khqr.Field("59", name))
            .Append(Khqr.Field("60", Plain(original.GetValueOrDefault("60", string.Empty), 15) is { Length: > 0 } city ? city : "Phnom Penh"))
            .Append(Khqr.Field("99", Khqr.Field("00", Khqr.Millis(from)) + Khqr.Field("01", Khqr.Millis(from + Lifetime))))
            .Append("6304")
            .ToString();
        return body + Khqr.Crc16(body).ToString("X4", CultureInfo.InvariantCulture);
    }

    private static string? AccountField(string? khqr, string accountNumber)
    {
        if (khqr is not null)
        {
            var fields = KhqrAccount.Fields(khqr);
            return fields.TryGetValue("29", out var person) ? Khqr.Field("29", person)
                : fields.TryGetValue("30", out var shop) ? Khqr.Field("30", shop)
                : null;
        }

        return accountNumber.Contains('@', StringComparison.Ordinal) && accountNumber.Length <= 32
            ? Khqr.Field("29", Khqr.Field("00", accountNumber))
            : null;
    }

    private static string Plain(string text, int max)
    {
        var plain = new string(text.Where(c => c is >= ' ' and <= '~').ToArray()).Trim();
        return plain.Length <= max ? plain : plain[..max].Trim();
    }
}
