using Npgsql;
using CamCare.Application.Common;
using CamCare.Domain.Common;

namespace CamCare.Infrastructure.Persistence;

/// <summary>Turns database rule violations into exceptions that the API already knows how to answer.</summary>
internal static class PostgresExceptionTranslator
{
    public static Exception Translate(PostgresException error)
    {
        switch (error.SqlState)
        {
            case PostgresErrorCodes.ExclusionViolation:
                return new DataConflictException("booking.slot_taken", "The provider already has a booking at that time.");
            case PostgresErrorCodes.UniqueViolation:
                return new DataConflictException("data.duplicate", "That record already exists.");
            case PostgresErrorCodes.ForeignKeyViolation:
                return new DataConflictException("data.reference", "A related record does not exist.");
            case PostgresErrorCodes.CheckViolation:
            case PostgresErrorCodes.IntegrityConstraintViolation:
                // The database message is logged by EF Core; the client gets a generic answer.
                return new DomainException("data.rule", "The change breaks a data rule.");
            default:
                return error;
        }
    }
}
