using CamCare.Api.Infrastructure;
using CamCare.Application.Features.Bookings;
using CamCare.Domain.Auth;
using CamCare.Domain.Bookings;

namespace CamCare.Api.Endpoints;

public sealed record RequestBookingBody(
    Guid ServiceId,
    Guid? AddressId,
    string AddressLine,
    string AddressDistrict,
    string? ProblemDescription,
    DateTimeOffset? PreferredStart,
    DateTimeOffset? PreferredEnd,
    decimal? Latitude = null,
    decimal? Longitude = null,
    List<Guid>? AlsoServiceIds = null);

public static class BookingEndpoints
{
    private const int MaxText = 255;
    private const int MaxProblem = 2000;

    public static RouteGroupBuilder MapBookingEndpoints(this RouteGroupBuilder group)
    {
        group.MapPost("/bookings", async (RequestBookingBody body, RequestBookingHandler handler, CancellationToken cancellationToken) =>
            {
                var errors = Validate(body);
                if (errors.Count > 0)
                {
                    return Results.ValidationProblem(errors);
                }

                var result = await handler.HandleAsync(
                    new RequestBookingCommand(body.ServiceId, body.AddressId, body.AddressLine, body.AddressDistrict, body.ProblemDescription, body.PreferredStart, body.PreferredEnd, body.Latitude, body.Longitude) { AlsoServiceIds = body.AlsoServiceIds ?? [] },
                    cancellationToken);

                return result.IsSuccess
                    ? Results.Created($"/api/v1/bookings/{result.Value!.Id}", result.Value)
                    : result.Failure!.ToProblem();
            })
            .RequireAuthorization(Policies.Customer)
            .WithName("RequestBooking")
            .WithTags("Bookings");

        // Before asking for a price: who else can do this job, at this place and time.
        group.MapGet("/services/{id:guid}/providers-to-ask", async (Guid id, DateTimeOffset? start, decimal? lat, decimal? lng, string? district, AskSeveralHandler handler, CancellationToken cancellationToken) =>
                (await handler.ListAsync(id, start?.ToUniversalTime(), MapPin.From(lat, lng), string.IsNullOrWhiteSpace(district) ? null : district.Trim(), cancellationToken)).ToOk())
            .RequireAuthorization(Policies.Customer)
            .WithName("ListProvidersToAsk")
            .WithTags("Bookings");

        // Afterwards: the answers of all the providers who were asked.
        group.MapGet("/price-requests/{id:guid}", async (Guid id, string? lang, AskSeveralHandler handler, CancellationToken cancellationToken) =>
                (await handler.GetAsync(id, lang, cancellationToken)).ToOk())
            .RequireAuthorization(Policies.Customer)
            .WithName("GetPriceRequest")
            .WithTags("Bookings");

        return group;
    }

    private static Dictionary<string, string[]> Validate(RequestBookingBody body)
    {
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(body.AddressLine) || body.AddressLine.Length > MaxText)
        {
            errors[nameof(body.AddressLine)] = [$"Give an address of up to {MaxText} characters."];
        }

        if (string.IsNullOrWhiteSpace(body.AddressDistrict) || body.AddressDistrict.Length > 60)
        {
            errors[nameof(body.AddressDistrict)] = ["Give a district of up to 60 characters."];
        }

        if (body.ProblemDescription is { Length: > MaxProblem })
        {
            errors[nameof(body.ProblemDescription)] = [$"Describe the problem in up to {MaxProblem} characters."];
        }

        return errors;
    }
}
