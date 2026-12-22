using System.Globalization;
using System.Text;
using CamCare.Application.Abstractions;
using CamCare.Application.Common;
using CamCare.Application.Features.Marketplace;
using CamCare.Application.Features.MoneySafety;
using CamCare.Domain.Bookings;

namespace CamCare.Application.Features.Admin;

public sealed record PayoutExportRow(DateTimeOffset PaidAt, string BusinessName, decimal Amount, string Currency, string Reference, string? PaidBy);

public sealed record BookingExportRow(
    string Code,
    DateTimeOffset CompletedAt,
    string Service,
    string Provider,
    string District,
    decimal Total,
    decimal Commission,
    decimal ProviderEarnings,
    string Currency);

/// <summary>Rows for the accounting exports, by time range (UTC, end exclusive).</summary>
public interface IExportQueries
{
    Task<IReadOnlyList<PayoutExportRow>> PayoutsAsync(DateTimeOffset since, DateTimeOffset until, CancellationToken cancellationToken);

    /// <summary>Bookings that became completed in the range, with the commission CamCare earned on each.</summary>
    Task<IReadOnlyList<BookingExportRow>> CompletedBookingsAsync(DateTimeOffset since, DateTimeOffset until, CancellationToken cancellationToken);
}

/// <summary>A CSV file to download.</summary>
public sealed record CsvFile(string FileName, byte[] Content);

/// <summary>
/// CSV files for the admin, which open in Excel or Google Sheets (UTF-8 with a byte order mark, so Khmer names show):
/// the payouts to make this week (with each provider's bank details, for the transfers), payouts already made, and
/// completed bookings with CamCare's commission. Dates are Phnom Penh days. Every export is written to the audit log,
/// because the payout file holds bank details.
/// </summary>
public sealed class ExportHandler(ICurrentUser user, IExportQueries queries, AdminMoneyHandler money, IAuditLog audit, IUnitOfWork unitOfWork, IClock clock)
{
    public const int MaxDays = 366;
    private static readonly TimeSpan Cambodia = TimeSpan.FromHours(7);

    public async Task<Result<CsvFile>> PayoutsDueAsync(CancellationToken cancellationToken)
    {
        if (Guard.AdminWithMfa(user, out var adminId) is { } denied)
        {
            return Guard.Fail<CsvFile>(denied);
        }

        var queue = await money.GetAsync(cancellationToken);
        if (!queue.IsSuccess)
        {
            return Guard.Fail<CsvFile>(queue.Failure!);
        }

        var csv = new Csv("Provider", "Phone", "Bank or wallet", "Account name", "Account number", "Currency", "Amount to pay", "Earned in total", "Paid before", "Last paid");
        foreach (var payee in queue.Value!.Payouts)
        {
            foreach (var b in payee.Balances.Where(b => b.Available > 0))
            {
                csv.Row(payee.BusinessName, payee.Phone, payee.Account?.BankName, payee.Account?.AccountName, payee.Account?.AccountNumber,
                    b.Currency, Money(b.Available), Money(b.Earned), Money(b.PaidOut), payee.LastPaidAt is { } at ? Day(at) : null);
            }
        }

        await LogAsync(adminId, "export.payouts_due", cancellationToken);
        return Result.Ok(new CsvFile($"camcare-payouts-due-{Day(clock.UtcNow)}.csv", csv.ToBytes()));
    }

    public async Task<Result<CsvFile>> PayoutsAsync(DateOnly? from, DateOnly? to, CancellationToken cancellationToken)
    {
        if (Guard.AdminWithMfa(user, out var adminId) is { } denied)
        {
            return Guard.Fail<CsvFile>(denied);
        }

        if (Range(from, to) is not { } range)
        {
            return RangeProblem();
        }

        var rows = await queries.PayoutsAsync(range.From, range.To, cancellationToken);
        var csv = new Csv("Paid on", "Provider", "Currency", "Amount", "Transfer reference", "Paid by");
        foreach (var r in rows)
        {
            csv.Row(Day(r.PaidAt), r.BusinessName, r.Currency, Money(r.Amount), r.Reference, r.PaidBy);
        }

        await LogAsync(adminId, "export.payouts", cancellationToken);
        return Result.Ok(new CsvFile($"camcare-payouts-{range.Name}.csv", csv.ToBytes()));
    }

    public async Task<Result<CsvFile>> BookingsAsync(DateOnly? from, DateOnly? to, CancellationToken cancellationToken)
    {
        if (Guard.AdminWithMfa(user, out var adminId) is { } denied)
        {
            return Guard.Fail<CsvFile>(denied);
        }

        if (Range(from, to) is not { } range)
        {
            return RangeProblem();
        }

        var rows = await queries.CompletedBookingsAsync(range.From, range.To, cancellationToken);
        var csv = new Csv("Booking", "Completed on", "Service", "Provider", "District", "Currency", "Total", "CamCare commission", "Provider earnings");
        foreach (var r in rows)
        {
            csv.Row(r.Code, Day(r.CompletedAt), r.Service, r.Provider, r.District, r.Currency, Money(r.Total), Money(r.Commission), Money(r.ProviderEarnings));
        }

        await LogAsync(adminId, "export.bookings", cancellationToken);
        return Result.Ok(new CsvFile($"camcare-bookings-{range.Name}.csv", csv.ToBytes()));
    }

    private async Task LogAsync(Guid adminId, string action, CancellationToken cancellationToken)
    {
        await audit.RecordAsync(adminId, action, "export", null, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    /// <summary>From the first to the last day, both included, in Phnom Penh. Without dates: the last 30 days up to today.</summary>
    private (DateTimeOffset From, DateTimeOffset To, string Name)? Range(DateOnly? from, DateOnly? to)
    {
        var today = DateOnly.FromDateTime(clock.UtcNow.ToOffset(Cambodia).DateTime);
        var last = to ?? today;
        var first = from ?? last.AddDays(-29);
        if (first > last || last.DayNumber - first.DayNumber + 1 > MaxDays)
        {
            return null;
        }

        var start = new DateTimeOffset(first.ToDateTime(TimeOnly.MinValue), Cambodia);
        var end = new DateTimeOffset(last.AddDays(1).ToDateTime(TimeOnly.MinValue), Cambodia);
        return (start, end, $"{first:yyyy-MM-dd}-to-{last:yyyy-MM-dd}");
    }

    private static Result<CsvFile> RangeProblem() =>
        Result.Fail<CsvFile>(ErrorKind.Validation, "export.range", $"Choose a start day on or before the end day, at most {MaxDays} days apart.");

    private static string Day(DateTimeOffset at) => at.ToOffset(Cambodia).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Money(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);
}

/// <summary>Writes CSV the way spreadsheets read it, and keeps a cell from being run as a formula.</summary>
public sealed class Csv(params string[] header)
{
    private readonly StringBuilder _text = new StringBuilder().AppendJoin(',', header.Select(Cell)).Append("\r\n");

    public void Row(params string?[] cells) => _text.AppendJoin(',', cells.Select(Cell)).Append("\r\n");

    public byte[] ToBytes() => [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(_text.ToString())];

    /// <summary>
    /// Quotes a cell when it holds a comma, quote or line break. A cell that starts like a formula (=, +, -, @, tab) gets a
    /// leading apostrophe, so a name such as "=HYPERLINK(...)" typed by a user cannot run in the admin's spreadsheet.
    /// Plain numbers (amounts like -5.00 never occur, but 12.50 does) are left as they are.
    /// </summary>
    public static string Cell(string? value)
    {
        var text = value ?? string.Empty;
        if (text.Length > 0 && "=+-@\t\r".Contains(text[0], StringComparison.Ordinal) && !decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out _))
        {
            text = "'" + text;
        }

        return text.AsSpan().IndexOfAny(",\"\r\n") >= 0 ? "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : text;
    }
}
