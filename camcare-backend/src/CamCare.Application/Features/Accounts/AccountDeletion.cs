using CamCare.Application.Abstractions;
using CamCare.Application.Common;
using CamCare.Application.Features.Marketplace;
using CamCare.Application.Features.MoneySafety;
using CamCare.Domain;

namespace CamCare.Application.Features.Accounts;

/// <summary>Why an account cannot be deleted yet. The apps show their own text for each code; the message is the English fallback.</summary>
public sealed record DeletionBlocker(string Code, string Message, IReadOnlyList<string> BookingCodes);

/// <summary>Whether the account can be deleted now, and whether the password is needed to confirm.</summary>
public sealed record DeletionCheck(bool CanDelete, bool NeedsPassword, IReadOnlyList<DeletionBlocker> Blockers);

public sealed record DeleteAccountRequest(string? Password, bool Confirm);

/// <summary>The database side of deleting an account. Runs inside the request's transaction.</summary>
public interface IAccountDeletionStore
{
    /// <summary>Codes of the person's bookings (as customer or provider) that are not finished: still requested, priced, paid, being worked on or disputed.</summary>
    Task<IReadOnlyList<string>> OpenBookingCodesAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Codes of the person's bookings with a refund that CamCare has not sent yet.</summary>
    Task<IReadOnlyList<string>> RefundsOwedAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Anonymises the account: name "Deleted user", no phone, email, password or authenticator, sessions ended, saved addresses,
    /// Telegram link, alerts and the address on past bookings removed. For a provider also: hidden from search, services off,
    /// payout account, photos and documents removed. Returns the storage keys of the removed files.
    /// </summary>
    Task<IReadOnlyList<string>> EraseAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken);
}

/// <summary>
/// "Delete my account", for customers and providers. The account is anonymised rather than removed: bookings, payments,
/// the ledger, reviews and chats stay (the law and the other person need them), shown as "Deleted user" or "Former customer".
/// It waits while money or a job is in progress: open bookings, a refund CamCare still owes, or earnings not yet paid out.
/// The password confirms it is really the account owner (accounts made with a phone code confirm with a tick).
/// Admin accounts are not deleted this way.
/// </summary>
public sealed class AccountDeletionHandler(
    ICurrentUser user,
    IUserRepository users,
    IPasswordHasher hasher,
    IAccountDeletionStore store,
    IMoneyStore money,
    IEarningsSource earnings,
    IFileStorage storage,
    IAuditLog audit,
    IUnitOfWork unitOfWork,
    IClock clock,
    IAccountStatusCache? statusCache = null)
{
    public async Task<Result<DeletionCheck>> CheckAsync(CancellationToken cancellationToken)
    {
        if (Guard.SignedIn(user, out var userId) is { } signedOut)
        {
            return Guard.Fail<DeletionCheck>(signedOut);
        }

        var account = await users.FindByIdAsync(userId, cancellationToken);
        if (account is null || account.Status == UserStatus.Deleted)
        {
            return Guard.NotFound<DeletionCheck>("user");
        }

        var blockers = await BlockersAsync(account.Id, account.HasRole(UserRole.Admin), account.HasRole(UserRole.Provider), cancellationToken);
        return Result.Ok(new DeletionCheck(blockers.Count == 0, account.PasswordHash is not null, blockers));
    }

    public async Task<Result<bool>> DeleteAsync(DeleteAccountRequest request, CancellationToken cancellationToken)
    {
        if (Guard.SignedIn(user, out var userId) is { } signedOut)
        {
            return Guard.Fail<bool>(signedOut);
        }

        var account = await users.FindByIdAsync(userId, cancellationToken);
        if (account is null || account.Status == UserStatus.Deleted)
        {
            return Guard.NotFound<bool>("user");
        }

        if (!request.Confirm)
        {
            return Result.Fail<bool>(ErrorKind.Validation, "account.confirm", "Confirm that you want to delete your account.");
        }

        if (account.PasswordHash is { } hash && (string.IsNullOrEmpty(request.Password) || !hasher.Verify(request.Password, hash, out _)))
        {
            return Result.Fail<bool>(ErrorKind.Validation, "account.password", "That password is not right.");
        }

        var blockers = await BlockersAsync(account.Id, account.HasRole(UserRole.Admin), account.HasRole(UserRole.Provider), cancellationToken);
        if (blockers.Count > 0)
        {
            return Result.Fail<bool>(ErrorKind.Conflict, "account." + blockers[0].Code, blockers[0].Message);
        }

        var now = clock.UtcNow;
        await unitOfWork.CheckpointAsync(cancellationToken);
        var files = await store.EraseAsync(account.Id, now, cancellationToken);
        await audit.RecordAsync(account.Id, "account.deleted", "user", account.Id, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        statusCache?.Forget(account.Id);

        // Files go after the database has committed: a file left behind is harmless, a record pointing to a missing file is not.
        foreach (var key in files)
        {
            try
            {
                await storage.DeleteAsync(key, CancellationToken.None);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Best effort; the key is no longer referenced anywhere.
            }
        }

        return Result.Ok(true);
    }

    private async Task<IReadOnlyList<DeletionBlocker>> BlockersAsync(Guid userId, bool isAdmin, bool isProvider, CancellationToken cancellationToken)
    {
        var blockers = new List<DeletionBlocker>();
        if (isAdmin)
        {
            blockers.Add(new DeletionBlocker("admin_account", "Admin accounts are removed by another admin, not from here.", []));
            return blockers;
        }

        var open = await store.OpenBookingCodesAsync(userId, cancellationToken);
        if (open.Count > 0)
        {
            blockers.Add(new DeletionBlocker("open_bookings", "Finish or cancel your open bookings first.", open));
        }

        var refunds = await store.RefundsOwedAsync(userId, cancellationToken);
        if (refunds.Count > 0)
        {
            blockers.Add(new DeletionBlocker("refund_owed", "CamCare still owes you a refund. We will send it first.", refunds));
        }

        if (isProvider)
        {
            var history = await money.ListPayoutsAsync(userId, cancellationToken);
            var balances = await PayoutMath.BalancesAsync(userId, earnings, history, clock.UtcNow, cancellationToken);
            if (balances.Any(b => b.Available > 0 || b.Clearing > 0))
            {
                blockers.Add(new DeletionBlocker("unpaid_earnings", "You have earnings CamCare has not paid out yet. They are paid on a Monday, once 7 days have passed since the job.", []));
            }
        }

        return blockers;
    }
}
