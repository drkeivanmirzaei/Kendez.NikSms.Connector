using NikSms.Connector.Core.Models;
using NikSms.Connector.NikSmsClient.Models;
using NikSms.Connector.NikSmsClient.RateLimiting;
using NikSms.Connector.NikSmsClient.Resilience;

namespace NikSms.Connector.Tests;

public sealed class AdaptiveRateLimiterAndCircuitBreakerTests
{
    private sealed class AdjustableTimeProvider(DateTimeOffset startUtc) : TimeProvider
    {
        private DateTimeOffset _utcNow = startUtc;
        public override DateTimeOffset GetUtcNow() => _utcNow;
        public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
    }

    [Fact]
    public async Task AdaptiveRateLimiter_ShrinksEffectiveRpsTo90PercentAndTracksCooldown()
    {
        var clock = new AdjustableTimeProvider(new DateTimeOffset(2026, 11, 30, 10, 0, 0, TimeSpan.Zero));
        using var limiter = new AdaptiveRateLimiter(new WorkerSettings { SingleRps = 14 }, clock);

        await limiter.AcquireAsync(NikSmsRateCategory.Single);
        limiter.ApplyServerFeedback(NikSmsRateCategory.Single, serverLimit: 16, retryAfterSeconds: 2);

        var snap = limiter.GetSnapshot()[NikSmsRateCategory.Single];
        Assert.Equal(14, snap.ConfiguredRps);
        Assert.Equal(14, snap.EffectiveRps); // floor(16 * 0.90) = 14
        Assert.Equal(clock.GetUtcNow().AddSeconds(2), snap.CooldownUntilUtc);

        limiter.ApplyServerFeedback(NikSmsRateCategory.Single, serverLimit: 10, retryAfterSeconds: null);
        Assert.Equal(9, limiter.GetSnapshot()[NikSmsRateCategory.Single].EffectiveRps);

        clock.Advance(TimeSpan.FromSeconds(3));
        Assert.Null(limiter.GetSnapshot()[NikSmsRateCategory.Single].CooldownUntilUtc);

        limiter.UpdateLimits(new WorkerSettings { SingleRps = 20 });
        Assert.Equal(20, limiter.GetSnapshot()[NikSmsRateCategory.Single].EffectiveRps);
    }

    [Fact]
    public void AccountCircuitBreaker_TripsOnAccountBlockersAndIgnoresMessageOrRateLimitErrors()
    {
        var breaker = new AccountCircuitBreaker();

        // 429 rate limit must NOT trip account circuit breaker
        Assert.False(breaker.TryTripFromResult(new NikSmsApiResult<NikSmsSendResult>
        {
            Outcome = NikSmsOutcomeKind.RateLimited,
            HttpStatusCode = 429,
            BlockType = NikSmsBlockType.RateLimitExceeded
        }));
        Assert.False(breaker.GetState().IsOpen);

        // Single bad phone must NOT trip account circuit breaker
        Assert.False(breaker.TryTripFromResult(new NikSmsApiResult<NikSmsSendResult>
        {
            Outcome = NikSmsOutcomeKind.MessageRejected,
            HttpStatusCode = 200,
            MessageStatus = NikSmsMessageStatus.ReceptionNumberIsIncorrect
        }));
        Assert.False(breaker.GetState().IsOpen);

        // CreditBlocked DOES trip with credit auto-recovery enabled
        Assert.True(breaker.TryTripFromResult(new NikSmsApiResult<NikSmsSendResult>
        {
            Outcome = NikSmsOutcomeKind.AccountBlocked,
            HttpStatusCode = 401,
            BlockType = NikSmsBlockType.CreditBlocked
        }));
        var state = breaker.GetState();
        Assert.True(state.IsOpen);
        Assert.Equal(CircuitBreakerTripKind.InsufficientCredit, state.Kind);
        Assert.True(state.CanAutoRecoverByCreditCheck);
        Assert.False(state.CanAutoRecoverByExpiryCheck);

        breaker.Reset();
        Assert.False(breaker.GetState().IsOpen);

        // PanelExpired DOES trip with expiry auto-recovery enabled
        Assert.True(breaker.TryTripFromResult(new NikSmsApiResult<NikSmsSendResult>
        {
            Outcome = NikSmsOutcomeKind.AccountBlocked,
            HttpStatusCode = 401,
            BlockType = NikSmsBlockType.PanelExpired
        }));
        Assert.True(breaker.GetState().CanAutoRecoverByExpiryCheck);

        // SenderNumberFaultSet trips as config issue
        Assert.True(breaker.TryTripFromResult(new NikSmsApiResult<NikSmsSendResult>
        {
            Outcome = NikSmsOutcomeKind.AccountBlocked,
            HttpStatusCode = 401,
            BlockType = NikSmsBlockType.SenderNumberFaultSet
        }));
        Assert.Equal(CircuitBreakerTripKind.SenderNumberConfig, breaker.GetState().Kind);
    }
}
