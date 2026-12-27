using CamCare.Api.Infrastructure;
using CamCare.Application.Abstractions;
using CamCare.Application.Payments;
using CamCare.Domain;
using CamCare.Domain.Auth;

namespace CamCare.Api.Endpoints;

/// <summary>
/// Paying for a booking with KHQR. The customer asks for a code, shows it as a QR image, pays in any Bakong banking app,
/// then asks for the payment again every few seconds until its status is "succeeded".
/// </summary>
public static class PaymentEndpoints
{
    public static RouteGroupBuilder MapPaymentEndpoints(this RouteGroupBuilder v1, IWebHostEnvironment environment)
    {
        v1.MapPost("/bookings/{id:guid}/payments/khqr", async (Guid id, PaymentHandler handler, CancellationToken ct) =>
            (await handler.StartKhqrAsync(id, ct)).ToOk())
            .RequireAuthorization(Policies.Customer).WithTags("Payments").WithName("StartKhqrPayment");

        v1.MapPost("/extra-work/{id:guid}/payments/khqr", async (Guid id, PaymentHandler handler, CancellationToken ct) =>
            (await handler.StartExtraKhqrAsync(id, ct)).ToOk())
            .RequireAuthorization(Policies.Customer).WithTags("Payments").WithName("StartExtraWorkPayment");

        v1.MapGet("/payments/{id:guid}", async (Guid id, PaymentHandler handler, CancellationToken ct) =>
            (await handler.GetAsync(id, ct)).ToOk())
            .WithTags("Payments").WithName("GetPayment");

        // Development only: pretend the customer paid, so the flow can be tried without a bank. Never mapped in production.
        if (environment.IsDevelopment())
        {
            // The simulator is resolved by hand: with a real Bakong token it is not registered, and a missing service
            // parameter would otherwise be read from the request body.
            v1.MapPost("/dev/payments/{id:guid}/simulate-paid", async (Guid id, IPaymentRepository payments, IServiceProvider services, CancellationToken ct) =>
            {
                if (services.GetService<IPaymentSimulator>() is not { } simulator)
                {
                    return Results.NotFound();
                }

                var payment = await payments.FindAsync(id, ct);
                if (payment?.QrMd5 is not { } md5 || payment.Status != PaymentStatus.Pending)
                {
                    return Results.NotFound();
                }

                simulator.MarkPaid(md5, payment.Amount, payment.Currency);
                return Results.NoContent();
            }).WithTags("Development").WithName("SimulateKhqrPaid").ExcludeFromDescription();
        }

        return v1;
    }
}
