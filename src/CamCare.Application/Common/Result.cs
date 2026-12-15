namespace CamCare.Application.Common;

public enum ErrorKind
{
    Validation,
    Unauthorized,
    Forbidden,
    NotFound,
    Conflict,
    TooManyRequests,
}

/// <summary>An expected failure. The code is stable and safe to show to clients.</summary>
public sealed record Failure(ErrorKind Kind, string Code, string Message);

public sealed class Result<T>
{
    internal Result(T? value, Failure? failure)
    {
        Value = value;
        Failure = failure;
    }

    public T? Value { get; }
    public Failure? Failure { get; }
    public bool IsSuccess => Failure is null;
}

/// <summary>Creates results. Kept apart from <see cref="Result{T}"/> so the generic type has no static members.</summary>
public static class Result
{
    public static Result<T> Ok<T>(T value) => new(value, null);

    public static Result<T> Fail<T>(ErrorKind kind, string code, string message) => new(default, new Failure(kind, code, message));
}
