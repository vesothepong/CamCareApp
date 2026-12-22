using CamCare.Api.Infrastructure;
using CamCare.Application.Features.Bookings;
using CamCare.Domain.Auth;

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
    decimal? Longitude = null);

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
                    new RequestBookingCommand(body.ServiceId, body.AddressId, body.AddressLine, body.AddressDistrict, body.ProblemDescription, body.PreferredStart, body.PreferredEnd, body.Latitude, body.Longitude),
                    cancellationToken);

                return result.IsSuccess
                    ? Results.Created($"/api/v1/bookings/{result.Value!.Id}", result.Value)
                    : result.Failure!.ToProblem();
            })
            .RequireAuthorization(Policies.Customer)
            .WithName("RequestBooking")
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
