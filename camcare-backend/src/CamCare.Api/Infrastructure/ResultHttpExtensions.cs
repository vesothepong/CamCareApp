using CamCare.Application.Common;

namespace CamCare.Api.Infrastructure;

public static class ResultHttpExtensions
{
    public static IResult ToProblem(this Failure failure)
    {
        var status = failure.Kind switch
        {
            ErrorKind.Validation => StatusCodes.Status422UnprocessableEntity,
            ErrorKind.Unauthorized => StatusCodes.Status401Unauthorized,
            ErrorKind.Forbidden => StatusCodes.Status403Forbidden,
            ErrorKind.NotFound => StatusCodes.Status404NotFound,
            ErrorKind.Conflict => StatusCodes.Status409Conflict,
            ErrorKind.TooManyRequests => StatusCodes.Status429TooManyRequests,
            ErrorKind.Unavailable => StatusCodes.Status503ServiceUnavailable,
            _ => StatusCodes.Status500InternalServerError,
        };

        return Results.Problem(
            title: failure.Message,
            statusCode: status,
            extensions: new Dictionary<string, object?> { ["code"] = failure.Code });
    }

    /// <summary>200 with the value, or the problem answer for the failure.</summary>
    public static IResult ToOk<T>(this Result<T> result) => result.IsSuccess ? Results.Ok(result.Value) : result.Failure!.ToProblem();
}
