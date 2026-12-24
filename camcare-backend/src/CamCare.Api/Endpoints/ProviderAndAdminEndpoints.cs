using CamCare.Api.Infrastructure;
using CamCare.Application.Features.Auth;
using CamCare.Application.Features.Providers;
using CamCare.Domain;
using CamCare.Domain.Auth;
using CamCare.Domain.Providers;
using Microsoft.AspNetCore.Mvc;

namespace CamCare.Api.Endpoints;

public sealed record DocumentBody(string DocType, string FileKey);

public sealed record SubmitApplicationBody(string BusinessName, ProviderType Type, string? Bio, List<DocumentBody> Documents, List<Guid> CategoryIds);

public sealed record DecisionBody(bool Approve, string? Reason, DateTimeOffset? Version = null);

public sealed record UpdateProviderProfileBody(string? Bio);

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

        // Correcting an application that is still waiting. Only new documents are sent; the others stay.
        v1.MapPut("/provider/application", async (SubmitApplicationBody body, ChangeProviderApplicationHandler handler, CancellationToken ct) =>
            {
                var errors = Validate(body, minDocuments: 0);
                return errors.Count > 0
                    ? Results.ValidationProblem(errors)
                    : (await handler.HandleAsync(
                        new SubmitProviderApplicationCommand(body.BusinessName, body.Type, body.Bio, body.Documents.Select(d => new ApplicationDocument(d.DocType, d.FileKey)).ToList(), body.CategoryIds),
                        ct)).ToOk();
            })
            .RequireAuthorization(Policies.Customer)
            .WithTags("Providers")
            .WithName("ChangeProviderApplication");

        // The application form (web platform, step 10.3): documents first, then the application that lists them.
        v1.MapPost("/provider/documents", async (IFormFile? file, [FromForm] string? docType, UploadProviderDocumentHandler handler, CancellationToken ct) =>
            {
                if (file is null || file.Length == 0)
                {
                    return Results.ValidationProblem(new Dictionary<string, string[]> { ["file"] = ["Attach the document as the form field 'file'."] });
                }

                if (file.Length > ProviderDocumentFiles.MaxPdfBytes)
                {
                    return Results.Problem(statusCode: StatusCodes.Status413PayloadTooLarge, title: "A document can be at most 8 MB.",
                        extensions: new Dictionary<string, object?> { ["code"] = "provider.document_too_large" });
                }

                using var buffer = new MemoryStream((int)file.Length);
                await file.CopyToAsync(buffer, ct);
                var result = await handler.HandleAsync(docType ?? string.Empty, buffer.ToArray(), ct);
                return result.IsSuccess ? Results.Ok(result.Value) : result.Failure!.ToProblem();
            })
            .DisableAntiforgery()
            .RequireAuthorization(Policies.Customer)
            .WithTags("Providers")
            .WithName("UploadProviderDocument");

        v1.MapGet("/provider/application", async (GetMyApplicationHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(ct)).ToOk())
            .RequireAuthorization()
            .WithTags("Providers")
            .WithName("GetMyProviderApplication");

        v1.MapPatch("/provider/profile", async (UpdateProviderProfileBody body, UpdateProviderProfileHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(new UpdateProviderProfileCommand(body.Bio), ct)).ToOk())
            .WithTags("Provider")
            .RequireAuthorization(Policies.Provider)
            .WithName("UpdateMyProviderProfile");

        v1.MapGet("/provider/required-documents", async ([FromQuery] Guid[]? categoryIds, RequiredDocumentsHandler handler, CancellationToken ct) =>
                Results.Ok(await handler.HandleAsync(categoryIds ?? [], ct)))
            .RequireAuthorization()
            .WithTags("Providers")
            .WithName("RequiredProviderDocuments");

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

        // The history behind the queue: what was approved or rejected, newest decision first.
        admin.MapGet("/provider-applications/decided", async (string? status, string? q, int? page, int? pageSize, ListDecidedApplicationsHandler handler, CancellationToken ct) =>
        {
            if (status is not ("approved" or "rejected"))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["status"] = ["Use 'approved' or 'rejected'."] });
            }

            return (await handler.HandleAsync(status == "approved", q, page, pageSize, ct)).ToOk();
        }).RequireAuthorization(Policies.AdminWithMfa).WithName("ListDecidedApplications");

        admin.MapGet("/provider-applications/{providerId:guid}", async (Guid providerId, ApplicationReviewHandler handler, CancellationToken ct) =>
        {
            var result = await handler.HandleAsync(providerId, ct);
            return result.IsSuccess ? Results.Ok(result.Value) : result.Failure!.ToProblem();
        }).RequireAuthorization(Policies.AdminWithMfa).WithName("ReviewProviderApplication");

        admin.MapPost("/provider-applications/{providerId:guid}/decision", async (Guid providerId, DecisionBody body, DecideProviderApplicationHandler handler, CancellationToken ct) =>
        {
            var result = await handler.HandleAsync(new DecideProviderApplicationCommand(providerId, body.Approve, body.Reason, body.Version), ct);
            return result.IsSuccess ? Results.Ok(result.Value) : result.Failure!.ToProblem();
        }).RequireAuthorization(Policies.AdminWithMfa).WithName("DecideProviderApplication");

        return v1;
    }

    private static Dictionary<string, string[]> Validate(SubmitApplicationBody body, int minDocuments = 1)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(body.BusinessName) || body.BusinessName.Length > 150)
        {
            errors[nameof(body.BusinessName)] = ["Give a business name of up to 150 characters."];
        }

        if (body.Documents is null || body.Documents.Count > 10 || body.Documents.Count < minDocuments || body.Documents.Any(d => string.IsNullOrWhiteSpace(d.DocType) || d.DocType.Length > 30 || string.IsNullOrWhiteSpace(d.FileKey) || d.FileKey.Length > 255))
        {
            errors[nameof(body.Documents)] = [$"Send between {minDocuments} and 10 documents, each with a type and a file."];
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
