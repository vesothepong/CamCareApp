using CamCare.Application.Common;
using Microsoft.AspNetCore.Mvc;

namespace CamCare.Api.Infrastructure;

/// <summary>
/// Errors in the language of the app that asked: both apps send theirs in Accept-Language. The stable <c>code</c> stays as it
/// is, and a message without a translation stays in English.
/// </summary>
public static class ProblemLanguage
{
    public static void Translate(HttpRequest request, ProblemDetails problem)
    {
        if (!request.Headers.AcceptLanguage.ToString().StartsWith("km", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        problem.Title = KhmerMessages.Find(problem.Title) ?? problem.Title;
        problem.Detail = KhmerMessages.Find(problem.Detail) ?? problem.Detail;
        if (problem is HttpValidationProblemDetails validation)
        {
            foreach (var field in validation.Errors.Keys.ToList())
            {
                validation.Errors[field] = validation.Errors[field].Select(message => KhmerMessages.Find(message) ?? message).ToArray();
            }
        }
    }
}
