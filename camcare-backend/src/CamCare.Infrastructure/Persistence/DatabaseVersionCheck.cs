using Microsoft.Extensions.Hosting;
using Npgsql;

namespace CamCare.Infrastructure.Persistence;

/// <summary>
/// Runs first at start-up. Docker loads the schema and migrations only into an empty database, and keeps the database
/// from an earlier version (by folder name). Such a database would make features fail later with confusing errors,
/// so the API stops at once and says how to reset it.
/// </summary>
internal sealed class DatabaseVersionCheck(NpgsqlDataSource dataSource) : IHostedService
{
    private const string Reset = "Reset it with 'docker compose down -v', then 'docker compose up --build'. This deletes the local data.";

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        bool current;
        try
        {
            // password_resets comes from the newest migration, 007.
            await using var command = dataSource.CreateCommand("SELECT to_regclass('password_resets') IS NOT NULL");
            current = await command.ExecuteScalarAsync(cancellationToken) is true;
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.InvalidPassword)
        {
            throw new InvalidOperationException("The database refused POSTGRES_PASSWORD from .env: it was created earlier with another password. " + Reset, ex);
        }

        if (!current)
        {
            throw new InvalidOperationException(
                "The database is from an older version of CamCare (migration 007 is missing). Add it without losing data: "
                + "docker compose exec -T db psql -U postgres -d camcare -v ON_ERROR_STOP=1 < db/migrations/007_email_accounts.sql. Or: " + Reset);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
