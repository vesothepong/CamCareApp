namespace CamCare.Application.Common;

/// <summary>
/// Raised by the data layer when the database refuses a change that conflicts with existing data,
/// for example a booking that overlaps another booking of the same provider.
/// </summary>
public sealed class DataConflictException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}
