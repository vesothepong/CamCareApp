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
        // Each newer migration leaves a mark: password_resets comes from 007, disputes.provider_response from 008,
        // telegram_links from 009, reports from 010,
        // commission_rules.changed_by from 011, bookings.request_group_id from 022, extra_works from 023, provider_marks from 024,
        // reviews.reasons from 025, provider_checks from 026, bookings.done_asked_at from 027,
        // bookings.provider_confirmed_at from 028.
        (string Sql, string File)[] migrations =
        [
            ("SELECT to_regclass('password_resets') IS NOT NULL", "007_email_accounts.sql"),
            ("SELECT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'disputes' AND column_name = 'provider_response')", "008_money_safety.sql"),
            ("SELECT to_regclass('telegram_links') IS NOT NULL", "009_alerts.sql"),
            ("SELECT to_regclass('reports') IS NOT NULL", "010_trust.sql"),
            ("SELECT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'commission_rules' AND column_name = 'changed_by')", "011_accounts.sql"),
            ("SELECT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'bookings' AND column_name = 'request_group_id')", "022_ask_several.sql"),
            ("SELECT to_regclass('extra_works') IS NOT NULL", "023_extra_work.sql"),
            ("SELECT to_regclass('provider_marks') IS NOT NULL", "024_problem_reports.sql"),
            ("SELECT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'reviews' AND column_name = 'reasons')", "025_review_reasons.sql"),
            ("SELECT to_regclass('provider_checks') IS NOT NULL", "026_provider_checks.sql"),
            ("SELECT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'bookings' AND column_name = 'done_asked_at')", "027_late_jobs.sql"),
            ("SELECT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'bookings' AND column_name = 'provider_confirmed_at')", "028_nobody_came.sql"),
        ];

        foreach (var (sql, file) in migrations)
        {
            bool present;
            try
            {
                await using var command = dataSource.CreateCommand(sql);
                present = await command.ExecuteScalarAsync(cancellationToken) is true;
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.InvalidPassword)
            {
                throw new InvalidOperationException("The database refused POSTGRES_PASSWORD from .env: it was created earlier with another password. " + Reset, ex);
            }

            if (!present)
            {
                throw new InvalidOperationException(
                    $"The database is from an older version of CamCare (migration {file[..3]} is missing). Add it without losing data: "
                    + $"docker compose exec -T db psql -U postgres -d camcare -v ON_ERROR_STOP=1 < db/migrations/{file}. Or: " + Reset);
            }
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
