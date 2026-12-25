using CamCare.Application.Abstractions;
using CamCare.Domain.Scheduling;

namespace CamCare.Application.Payments;

/// <summary>
/// Stands in front of Bakong and decides when to really ask. Bakong's Open API answers 100 requests a day, while the app
/// asks about a waiting payment every 3 seconds and the background checker every 10. So each code is asked about often
/// just after it was made, when people pay, then less often: about 16 requests for a code nobody pays, 2 to 6 for a paid one.
/// The count is kept in memory: after a restart it starts again, and Bakong's own refusal then stops the checks.
/// <paramref name="report"/> is told each time Bakong could not answer and why, for the log: customers only see "can't be confirmed right now".
/// </summary>
public sealed class PacedKhqrGateway(IKhqrGateway bakong, IClock clock, int dailyLimit, Action<string>? report = null) : IKhqrGateway, IDisposable
{
    public const int DefaultDailyLimit = 100;

    /// <summary>Kept for payments already waiting: no new code is given when fewer requests than this are left today.</summary>
    public const int Reserve = 20;

    private static readonly TimeSpan FirstAsk = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan TrustGoodAnswer = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan LongestBackoff = TimeSpan.FromMinutes(5);

    private readonly SemaphoreSlim _oneAtATime = new(1, 1);
    private readonly Dictionary<string, Watched> _codes = new(StringComparer.Ordinal);
    private DateOnly _day;
    private DateTimeOffset? _lastGoodAnswer;
    private DateTimeOffset _quietUntil;
    private TimeSpan _backoff;
    private string _lastProblem = "";

    private sealed class Watched(DateTimeOffset firstSeen)
    {
        public DateTimeOffset FirstSeen { get; } = firstSeen;
        public DateTimeOffset NextAsk { get; set; } = firstSeen + FirstAsk;
        public GatewayCheck? Paid { get; set; }
    }

    /// <summary>Requests sent to Bakong today (Cambodia time).</summary>
    public int UsedToday { get; private set; }

    public Task<GatewayCheck> CheckAsync(string md5, CancellationToken cancellationToken) => CheckAsync(md5, lastLook: false, cancellationToken);

    public async Task<GatewayCheck> CheckAsync(string md5, bool lastLook, CancellationToken cancellationToken)
    {
        await _oneAtATime.WaitAsync(cancellationToken);
        try
        {
            var now = clock.UtcNow;
            if (!_codes.TryGetValue(md5, out var code))
            {
                foreach (var old in _codes.Where(c => now - c.Value.FirstSeen > TimeSpan.FromHours(2)).Select(c => c.Key).ToList())
                {
                    _codes.Remove(old);
                }

                _codes[md5] = code = new Watched(now);
            }

            if (code.Paid is not null)
            {
                return code.Paid;
            }

            if (!lastLook && now < code.NextAsk)
            {
                return GatewayCheck.NotAsked;
            }

            var answer = await AskAsync(md5, now, cancellationToken);
            code.NextAsk = now + Gap(now - code.FirstSeen);
            code.Paid = answer.Paid ? answer : null;
            return answer;
        }
        finally
        {
            _oneAtATime.Release();
        }
    }

    public async Task EnsureReadyAsync(CancellationToken cancellationToken)
    {
        await _oneAtATime.WaitAsync(cancellationToken);
        try
        {
            var now = clock.UtcNow;
            StartDay(now);
            if (dailyLimit - UsedToday < Reserve)
            {
                var problem = $"Bakong's daily limit is nearly used ({UsedToday} of {dailyLimit} requests). No new KHQR codes until tomorrow.";
                report?.Invoke(problem);
                throw new GatewayUnavailableException(problem);
            }

            if (now < _quietUntil || _lastGoodAnswer is null || now - _lastGoodAnswer > TrustGoodAnswer)
            {
                await AskAsync(IKhqrGateway.UnusedMd5, now, cancellationToken);
            }
        }
        finally
        {
            _oneAtATime.Release();
        }
    }

    public void Dispose() => _oneAtATime.Dispose();

    private static TimeSpan Gap(TimeSpan age) => TimeSpan.FromSeconds(age.TotalMinutes switch { < 2 => 20, < 5 => 40, _ => 75 });

    private async Task<GatewayCheck> AskAsync(string md5, DateTimeOffset now, CancellationToken cancellationToken)
    {
        StartDay(now);
        if (now < _quietUntil)
        {
            throw new GatewayUnavailableException(_lastProblem);
        }

        if (UsedToday >= dailyLimit)
        {
            throw new GatewayUnavailableException($"Bakong's daily limit of {dailyLimit} requests is used. Waiting payments are checked again tomorrow.");
        }

        UsedToday++;
        try
        {
            var answer = await bakong.CheckAsync(md5, cancellationToken);
            _lastGoodAnswer = now;
            _backoff = TimeSpan.Zero;
            return answer;
        }
        catch (GatewayUnavailableException ex)
        {
            // A wrong token or an outage: wait longer each time, so the failed tries don't use up the day.
            _backoff = _backoff == TimeSpan.Zero ? TimeSpan.FromSeconds(30) : _backoff * 2;
            _backoff = _backoff > LongestBackoff ? LongestBackoff : _backoff;
            _quietUntil = now + _backoff;
            _lastProblem = ex.Message;
            report?.Invoke(ex.Message);
            throw;
        }
    }

    private void StartDay(DateTimeOffset now)
    {
        var today = DateOnly.FromDateTime(CambodiaTime.ToLocal(now).DateTime);
        if (today != _day)
        {
            _day = today;
            UsedToday = 0;
        }
    }
}
