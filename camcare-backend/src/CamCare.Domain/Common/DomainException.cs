namespace CamCare.Domain.Common;

/// <summary>Raised when a business rule is broken. The code is stable and safe to show to clients.</summary>
public sealed class DomainException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}
