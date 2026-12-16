using Microsoft.EntityFrameworkCore;
using CamCare.Application.Features.Marketplace;
using CamCare.Domain;
using CamCare.Domain.Payments;

namespace CamCare.Infrastructure.Persistence;

/// <summary>The provider's earnings lines in the ledger, with their bookings, in one SQL statement.</summary>
internal sealed class EarningsSource(AppDbContext db) : IEarningsSource
{
    public async Task<IReadOnlyList<EarningLine>> ListAsync(Guid providerId, CancellationToken cancellationToken)
    {
        var rows = await db.Set<LedgerEntry>().AsNoTracking()
            .Where(l => l.AccountType == LedgerAccount.Provider && l.AccountId == providerId
                && l.EntryType == LedgerEntryType.ProviderEarning && l.Direction == LedgerDirection.Credit && l.BookingId != null)
            .Join(db.Bookings.AsNoTracking(), l => l.BookingId, b => (Guid?)b.Id, (l, b) => new
            {
                b.Id,
                b.Code,
                b.Status,
                b.Total,
                b.CommissionAmount,
                l.Amount,
                l.Currency,
                l.CreatedAt,
            })
            .OrderByDescending(r => r.CreatedAt)
            .ToListAsync(cancellationToken);

        return rows.Select(r =>
        {
            var commission = r.CommissionAmount ?? 0m;
            return new EarningLine(r.Id, r.Code, r.Status, r.Total ?? r.Amount + commission, commission, r.Amount, r.Currency.Trim(), r.CreatedAt);
        }).ToList();
    }
}
