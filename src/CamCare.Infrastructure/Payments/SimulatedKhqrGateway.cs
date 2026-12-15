using System.Collections.Concurrent;
using CamCare.Application.Abstractions;

namespace CamCare.Infrastructure.Payments;

/// <summary>
/// Development stand-in for Bakong. Nothing is paid until <see cref="MarkPaid"/> is called (by the dev-only
/// "simulate paid" route), so the whole payment flow can be tried without a Bakong token or real money.
/// </summary>
internal sealed class SimulatedKhqrGateway : IKhqrGateway, IPaymentSimulator
{
    private readonly ConcurrentDictionary<string, GatewayCheck> _paid = new(StringComparer.Ordinal);

    public Task<GatewayCheck> CheckAsync(string md5, CancellationToken cancellationToken) =>
        Task.FromResult(_paid.TryGetValue(md5, out var check) ? check : new GatewayCheck(false, null, null, null));

    public void MarkPaid(string md5, decimal amount, string currency) =>
        _paid[md5] = new GatewayCheck(true, "sim-" + md5[..12], amount, currency);
}
