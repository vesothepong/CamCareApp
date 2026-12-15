using CamCare.Api.Infrastructure;
using CamCare.Application.Features.Auth;
using CamCare.Application.Features.Providers;
using CamCare.Domain;
using CamCare.Domain.Auth;
using CamCare.Domain.Providers;

namespace CamCare.Api.Endpoints;

public sealed record DocumentBody(string DocType, string FileKey);

public sealed record SubmitApplicationBody(string BusinessName, ProviderType Type, string? Bio, List<DocumentBody> Documents, List<Guid> CategoryIds);

public sealed record DecisionBody(bool Approve, string? Reason);

public static class ProviderAndAdminEndpoints
{
    public static RouteGroupBuilder MapProviderAndAdminEndpoints(this RouteGroupBuilder v1)
    {
        v1.MapPost("/provider/application", async (SubmitApplicationBody body, SubmitProviderApplicationHandler handler, CancellationToken ct) =>
            {
                var errors = Validate(body);
                if (errors.Count > 0)
                {
                    return Results.ValidationProblem(errors);
                }

                var result = await handler.HandleAsync(
                    new SubmitProviderApplicationCommand(body.BusinessName, body.Type, body.Bio, body.Documents.Select(d => new ApplicationDocument(d.DocType, d.FileKey)).ToList(), body.CategoryIds),
                    ct);
                return result.IsSuccess ? Results.Ok(result.Value) : result.Failure!.ToProblem();
            })
            .RequireAuthorization(Policies.Customer)
            .WithTags("Providers")
            .WithName("SubmitProviderApplication");

        var admin = v1.MapGroup("/admin").WithTags("Admin");

        // Setting up the authenticator needs an admin, but not yet a second factor: it is how an admin gets one.
        admin.MapPost("/mfa/enroll", async (BeginTotpEnrollmentHandler handler, CancellationToken ct) =>
        {
            var result = await handler.HandleAsync(ct);
            return result.IsSuccess ? Results.Ok(result.Value) : result.Failure!.ToProblem();
        }).RequireAuthorization(Policies.Admin).WithName("BeginMfaEnrollment");

        admin.MapPost("/mfa/confirm", async (ConfirmTotpBody body, ConfirmTotpHandler handler, CancellationToken ct) =>
        {
            var result = await handler.HandleAsync(new ConfirmTotpCommand(body.Code), ct);
            return result.IsSuccess ? Results.NoContent() : result.Failure!.ToProblem();
        }).RequireAuthorization(Policies.Admin).WithName("ConfirmMfaEnrollment");

        admin.MapGet("/provider-applications", async (ListPendingApplicationsHandler handler, CancellationToken ct) =>
        {
            var result = await handler.HandleAsync(ct);
            return result.IsSuccess ? Results.Ok(result.Value) : result.Failure!.ToProblem();
        }).RequireAuthorization(Policies.AdminWithMfa).WithName("ListPendingApplications");

        admin.MapPost("/provider-applications/{providerId:guid}/decision", async (Guid providerId, DecisionBody body, DecideProviderApplicationHandler handler, CancellationToken ct) =>
        {
            var result = await handler.HandleAsync(new DecideProviderApplicationCommand(providerId, body.Approve, body.Reason), ct);
            return result.IsSuccess ? Results.Ok(result.Value) : result.Failure!.ToProblem();
        }).RequireAuthorization(Policies.AdminWithMfa).WithName("DecideProviderApplication");

        return v1;
    }

    private static Dictionary<string, string[]> Validate(SubmitApplicationBody body)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(body.BusinessName) || body.BusinessName.Length > 150)
        {
            errors[nameof(body.BusinessName)] = ["Give a business name of up to 150 characters."];
        }

        if (body.Documents is null || body.Documents.Count is 0 or > 10 || body.Documents.Any(d => string.IsNullOrWhiteSpace(d.DocType) || d.DocType.Length > 30 || string.IsNullOrWhiteSpace(d.FileKey) || d.FileKey.Length > 255))
        {
            errors[nameof(body.Documents)] = ["Send between 1 and 10 documents, each with a type and a file."];
        }

        if (body.CategoryIds is null || body.CategoryIds.Count is 0 or > 20)
        {
            errors[nameof(body.CategoryIds)] = ["Choose between 1 and 20 categories."];
        }

        if (body.Bio is { Length: > 2000 })
        {
            errors[nameof(body.Bio)] = ["Keep the description under 2000 characters."];
        }

        return errors;
    }
}
