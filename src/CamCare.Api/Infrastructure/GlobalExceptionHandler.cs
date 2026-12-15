using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using CamCare.Application.Abstractions;
using CamCare.Application.Common;
using CamCare.Domain.Common;

namespace CamCare.Api.Infrastructure;

/// <summary>
/// The one place where exceptions become HTTP answers. Business-rule errors are explained to the client;
/// anything unexpected is logged in full and answered with a generic message and a trace id.
/// </summary>
public sealed partial class GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger, IProblemDetailsService problemDetails) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        int status;
        string title;
        string code;
        string? detail = null;

        switch (exception)
        {
            case DomainException domain:
                status = StatusCodes.Status422UnprocessableEntity;
                title = "The request breaks a business rule.";
                code = domain.Code;
                detail = domain.Message;
                break;
            case DataConflictException conflict:
                status = StatusCodes.Status409Conflict;
                title = "The request conflicts with existing data.";
                code = conflict.Code;
                detail = conflict.Message;
                break;
            case StorageUnavailableException:
                // Logged in full below (with the storage service's reason); the client only learns to try again.
                status = StatusCodes.Status503ServiceUnavailable;
                title = "Photo storage is unavailable. Try again later.";
                code = "storage.unavailable";
                break;
            case BadHttpRequestException:
                status = StatusCodes.Status400BadRequest;
                title = "The request could not be read.";
                code = "request.invalid";
                break;
            default:
                status = StatusCodes.Status500InternalServerError;
                title = "An unexpected error occurred.";
                code = "server.error";
                break;
        }

        if (status >= StatusCodes.Status500InternalServerError)
        {
            LogUnhandled(logger, exception, httpContext.Request.Method, httpContext.Request.Path);
        }
        else
        {
            LogRefused(logger, status, code, httpContext.Request.Method, httpContext.Request.Path);
        }

        httpContext.Response.StatusCode = status;
        var problem = new ProblemDetails { Status = status, Title = title, Detail = detail };
        problem.Extensions["code"] = code;
        problem.Extensions["traceId"] = httpContext.TraceIdentifier;

        return await problemDetails.TryWriteAsync(new ProblemDetailsContext { HttpContext = httpContext, ProblemDetails = problem });
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Unhandled exception on {Method} {Path}")]
    private static partial void LogUnhandled(ILogger logger, Exception exception, string method, PathString path);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Request refused with {Status} {Code} on {Method} {Path}")]
    private static partial void LogRefused(ILogger logger, int status, string code, string method, PathString path);
}
