using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using CamCare.Domain.Common;

namespace CamCare.Application.Payments;

/// <summary>What goes into one dynamic KHQR code (a code with a fixed amount that expires).</summary>
public sealed record KhqrRequest(
    string BakongAccountId,
    string MerchantName,
    string MerchantCity,
    decimal Amount,
    string Currency,
    string BillNumber,
    string? StoreLabel,
    string? TerminalLabel,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt);

/// <summary>The text a banking app scans, and its MD5, which Bakong uses to look the payment up.</summary>
public sealed record KhqrCode(string Payload, string Md5);

/// <summary>
/// Builds KHQR codes in the EMVCo merchant-presented format that the National Bank of Cambodia uses.
/// Each field is tag (2 digits) + length (2 digits) + value; the code ends with a CRC16 check.
/// </summary>
public static class Khqr
{
    private const string UsdCode = "840";
    private const string KhrCode = "116";

    public static KhqrCode Build(KhqrRequest request)
    {
        Validate(request);

        var account = Field("00", request.BakongAccountId);

        var extra = new StringBuilder();
        extra.Append(Field("01", request.BillNumber));
        if (!string.IsNullOrWhiteSpace(request.StoreLabel))
        {
            extra.Append(Field("03", request.StoreLabel));
        }

        if (!string.IsNullOrWhiteSpace(request.TerminalLabel))
        {
            extra.Append(Field("07", request.TerminalLabel));
        }

        var timestamps = Field("00", Millis(request.CreatedAt)) + Field("01", Millis(request.ExpiresAt));

        var body = new StringBuilder()
            .Append(Field("00", "01"))                       // payload format
            .Append(Field("01", "12"))                       // 12 = dynamic code, used once with an amount
            .Append(Field("29", account))                    // individual Bakong account
            .Append(Field("52", "5999"))                     // merchant category: other services
            .Append(Field("53", CurrencyCode(request.Currency)))
            .Append(Field("54", FormatAmount(request.Amount, request.Currency)))
            .Append(Field("58", "KH"))
            .Append(Field("59", request.MerchantName))
            .Append(Field("60", request.MerchantCity))
            .Append(Field("62", extra.ToString()))
            .Append(Field("99", timestamps))
            .Append("6304")
            .ToString();

        var payload = body + Crc16(body).ToString("X4", CultureInfo.InvariantCulture);
        return new KhqrCode(payload, Md5Hex(payload));
    }

    /// <summary>CRC-16/CCITT-FALSE (polynomial 0x1021, start 0xFFFF), as EMVCo requires.</summary>
    public static ushort Crc16(string text)
    {
        ushort crc = 0xFFFF;
        foreach (var b in Encoding.UTF8.GetBytes(text))
        {
            crc ^= (ushort)(b << 8);
            for (var i = 0; i < 8; i++)
            {
                crc = (crc & 0x8000) != 0 ? (ushort)((crc << 1) ^ 0x1021) : (ushort)(crc << 1);
            }
        }

        return crc;
    }

    /// <summary>True if the code ends with a correct CRC.</summary>
    public static bool HasValidCrc(string payload) =>
        payload.Length > 8
        && payload[^8..^4] == "6304"
        && string.Equals(payload[^4..], Crc16(payload[..^4]).ToString("X4", CultureInfo.InvariantCulture), StringComparison.Ordinal);

    /// <summary>Splits a code (or a nested field) into its top-level tags.</summary>
    public static IReadOnlyDictionary<string, string> Parse(string text)
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        var i = 0;
        while (i + 4 <= text.Length)
        {
            var tag = text.Substring(i, 2);
            var length = int.Parse(text.AsSpan(i + 2, 2), CultureInfo.InvariantCulture);
            fields[tag] = text.Substring(i + 4, length);
            i += 4 + length;
        }

        return fields;
    }

    public static string FormatAmount(decimal amount, string currency) =>
        currency == "KHR"
            ? decimal.Round(amount, 0).ToString("0", CultureInfo.InvariantCulture)
            : decimal.Round(amount, 2, MidpointRounding.AwayFromZero).ToString("0.00", CultureInfo.InvariantCulture);

    private static void Validate(KhqrRequest r)
    {
        if (string.IsNullOrWhiteSpace(r.BakongAccountId) || !r.BakongAccountId.Contains('@', StringComparison.Ordinal) || r.BakongAccountId.Length > 32)
        {
            throw new DomainException("khqr.account", "The Bakong account ID must look like name@bank and be at most 32 characters.");
        }

        if (r.Currency is not ("USD" or "KHR"))
        {
            throw new DomainException("khqr.currency", "KHQR supports USD and KHR only.");
        }

        if (r.Amount <= 0 || FormatAmount(r.Amount, r.Currency).Length > 13)
        {
            throw new DomainException("khqr.amount", "The amount must be above zero and at most 13 characters long.");
        }

        if (r.Currency == "KHR" && decimal.Truncate(r.Amount) != r.Amount)
        {
            throw new DomainException("khqr.amount", "Riel amounts must be whole numbers.");
        }

        RequireText(r.MerchantName, 25, "merchant name");
        RequireText(r.MerchantCity, 15, "merchant city");
        RequireText(r.BillNumber, 25, "bill number");
        if (r.StoreLabel is not null) { RequireText(r.StoreLabel, 25, "store label"); }
        if (r.TerminalLabel is not null) { RequireText(r.TerminalLabel, 25, "terminal label"); }

        if (r.ExpiresAt <= r.CreatedAt)
        {
            throw new DomainException("khqr.expiry", "A KHQR code must expire after it is created.");
        }
    }

    private static void RequireText(string value, int max, string name)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > max || value.Any(c => c < 0x20 || c > 0x7E))
        {
            throw new DomainException("khqr.text", $"The {name} must be 1 to {max} plain English characters.");
        }
    }

    internal static string Field(string tag, string value)
    {
        if (value.Length > 99)
        {
            throw new DomainException("khqr.field", $"KHQR field {tag} is too long.");
        }

        return tag + value.Length.ToString("00", CultureInfo.InvariantCulture) + value;
    }

    internal static string CurrencyCode(string currency) => currency == "USD" ? UsdCode : KhrCode;

    internal static string Millis(DateTimeOffset at) => at.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);

    private static string Md5Hex(string payload)
    {
#pragma warning disable CA5351 // MD5 is what Bakong uses to identify a code; it is not used for security here.
        var hash = MD5.HashData(Encoding.UTF8.GetBytes(payload));
#pragma warning restore CA5351
        return Convert.ToHexStringLower(hash);
    }
}
