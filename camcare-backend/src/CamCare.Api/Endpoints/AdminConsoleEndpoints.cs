using CamCare.Api.Infrastructure;
using CamCare.Application.Common;
using CamCare.Application.Features.Admin;
using CamCare.Domain;
using CamCare.Domain.Auth;

namespace CamCare.Api.Endpoints;

public sealed record UserStatusBody(bool Suspend);

/// <summary>The admin console (Phase 10.10): overview, bookings, payments and users. Every route needs an admin with a second factor.</summary>
public static class AdminConsoleEndpoints
{
    public static RouteGroupBuilder MapAdminConsoleEndpoints(this RouteGroupBuilder v1)
    {
        var admin = v1.MapGroup("/admin").WithTags("Admin").RequireAuthorization(Policies.AdminWithMfa);

        admin.MapGet("/overview", async (AdminOverviewHandler handler, CancellationToken ct) => (await handler.HandleAsync(ct)).ToOk())
            .WithName("AdminOverview");

        admin.MapGet("/bookings", async (string? q, string? status, int? page, int? pageSize, AdminListsHandler handler, CancellationToken ct) =>
        {
            if (!TryParse<BookingStatus>(status, out var parsed))
            {
                return BadFilter("status");
            }

            return (await handler.BookingsAsync(q, parsed, page, pageSize, ct)).ToOk();
        }).WithName("AdminListBookings");

        admin.MapGet("/payments", async (string? q, string? status, int? page, int? pageSize, AdminListsHandler handler, CancellationToken ct) =>
        {
            if (!TryParse<PaymentStatus>(status, out var parsed))
            {
                return BadFilter("status");
            }

            return (await handler.PaymentsAsync(q, parsed, page, pageSize, ct)).ToOk();
        }).WithName("AdminListPayments");

        admin.MapGet("/users", async (string? q, string? role, string? status, int? page, int? pageSize, AdminListsHandler handler, CancellationToken ct) =>
        {
            if (!TryParse<UserRole>(role, out var parsedRole))
            {
                return BadFilter("role");
            }

            if (!TryParse<UserStatus>(status, out var parsedStatus))
            {
                return BadFilter("status");
            }

            return (await handler.UsersAsync(q, parsedRole, parsedStatus, page, pageSize, ct)).ToOk();
        }).WithName("AdminListUsers");

        admin.MapPost("/users/{userId:guid}/status", async (Guid userId, UserStatusBody body, SetUserStatusHandler handler, CancellationToken ct) =>
            (await handler.HandleAsync(userId, body.Suspend, ct)).ToOk())
            .WithName("AdminSetUserStatus");

        return v1;
    }

    /// <summary>Filters arrive as the API writes them ("payment_pending"); empty means no filter.</summary>
    private static bool TryParse<T>(string? value, out T? parsed)
        where T : struct, Enum
    {
        parsed = null;
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        if (Enum.TryParse<T>(value.Replace("_", string.Empty, StringComparison.Ordinal), ignoreCase: true, out var result) && Enum.IsDefined(result)
            && !int.TryParse(value, out _))
        {
            parsed = result;
            return true;
        }

        return false;
    }

    private static IResult BadFilter(string name) =>
        new Failure(ErrorKind.Validation, "admin.filter", $"Unknown {name}.").ToProblem();
}
