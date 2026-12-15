using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;
using CamCare.Application.Abstractions;

namespace CamCare.Infrastructure.Persistence;

/// <summary>
/// Tells PostgreSQL who is acting by setting app.user_id on every connection that is opened or taken from the pool.
/// The booking status history trigger reads this value, so each status change records its actor.
/// </summary>
internal sealed class SessionUserInterceptor(ICurrentUser currentUser) : DbConnectionInterceptor
{
    private const string Sql = "SELECT set_config('app.user_id', @id, false)";

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        using var command = Build(connection);
        command.ExecuteNonQuery();
    }

    public override async Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        await using var command = Build(connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private DbCommand Build(DbConnection connection)
    {
        var command = connection.CreateCommand();
        command.CommandText = Sql;
        var parameter = command.CreateParameter();
        parameter.ParameterName = "id";
        parameter.Value = currentUser.UserId?.ToString() ?? string.Empty;
        command.Parameters.Add(parameter);
        return command;
    }
}
