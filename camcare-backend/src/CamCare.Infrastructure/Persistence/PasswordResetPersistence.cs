using Microsoft.EntityFrameworkCore;
using CamCare.Application.Features.Auth;

namespace CamCare.Infrastructure.Persistence;

/// <summary>The password_resets table, in SQL. A code works once, for 15 minutes, and locks after five wrong guesses.</summary>
internal sealed class PasswordResetStore(AppDbContext db) : IPasswordResetStore
{
    public async Task AddAsync(Guid userId, string codeHash, DateTimeOffset expiresAt, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var created = now.ToUniversalTime();
        var expires = expiresAt.ToUniversalTime();
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO password_resets (user_id, code_hash, expires_at, created_at)
            VALUES ({userId}, {codeHash}, {expires}, {created})
            """, cancellationToken);
    }

    public async Task<ResetCode?> FindOpenAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var at = now.ToUniversalTime();
        var max = (short)ResetPasswordHandler.MaxAttempts;
        var row = await db.Database.SqlQuery<ResetRow>($"""
            SELECT id AS "Id", code_hash AS "CodeHash", attempts::int AS "Attempts", expires_at AS "ExpiresAt"
            FROM password_resets
            WHERE user_id = {userId} AND consumed_at IS NULL AND expires_at > {at} AND attempts < {max}
            ORDER BY created_at DESC
            LIMIT 1
            """).FirstOrDefaultAsync(cancellationToken);
        return row is null ? null : new ResetCode(row.Id, row.CodeHash, row.Attempts, row.ExpiresAt);
    }

    public async Task RecordAttemptAsync(Guid id, CancellationToken cancellationToken) =>
        await db.Database.ExecuteSqlAsync($"UPDATE password_resets SET attempts = attempts + 1 WHERE id = {id}", cancellationToken);

    public async Task<bool> ConsumeAsync(Guid id, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var at = now.ToUniversalTime();
        var changed = await db.Database.ExecuteSqlAsync($"""
            UPDATE password_resets SET consumed_at = {at} WHERE id = {id} AND consumed_at IS NULL
            """, cancellationToken);
        return changed == 1;
    }

    public Task<int> CountSinceAsync(Guid userId, DateTimeOffset since, CancellationToken cancellationToken)
    {
        var from = since.ToUniversalTime();
        return db.Database.SqlQuery<int>($"""
            SELECT count(*)::int AS "Value" FROM password_resets WHERE user_id = {userId} AND created_at >= {from}
            """).SingleAsync(cancellationToken);
    }

    public async Task<DateTimeOffset?> LastCreatedAsync(Guid userId, CancellationToken cancellationToken)
    {
        var rows = await db.Database.SqlQuery<DateTimeOffset>($"""
            SELECT created_at AS "Value" FROM password_resets WHERE user_id = {userId} ORDER BY created_at DESC LIMIT 1
            """).ToListAsync(cancellationToken);
        return rows.Count == 0 ? null : rows[0];
    }
}

internal sealed class ResetRow
{
    public Guid Id { get; set; }

    public string CodeHash { get; set; } = string.Empty;

    public int Attempts { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }
}
