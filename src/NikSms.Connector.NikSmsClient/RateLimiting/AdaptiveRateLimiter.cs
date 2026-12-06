using System.Threading.RateLimiting;
using NikSms.Connector.Core.Models;
using NikSms.Connector.NikSmsClient.Models;

namespace NikSms.Connector.NikSmsClient.RateLimiting;

/// <summary>
/// Token-bucket rate limiter per NikSms category that cools down and adapts downward when 429 headers arrive.
/// </summary>
public sealed class AdaptiveRateLimiter : IAdaptiveRateLimiter, IDisposable
{
    private sealed class CategoryBucket : IDisposable
    {
        public int ConfiguredRps;
        public int EffectiveRps;
        public DateTimeOffset? CooldownUntilUtc;
        public TokenBucketRateLimiter Limiter;

        public CategoryBucket(int rps)
        {
            ConfiguredRps = Math.Max(1, rps);
            EffectiveRps = ConfiguredRps;
            Limiter = CreateLimiter(EffectiveRps);
        }

        public static TokenBucketRateLimiter CreateLimiter(int rps) => new(new TokenBucketRateLimiterOptions
        {
            TokenLimit = rps,
            TokensPerPeriod = rps,
            ReplenishmentPeriod = TimeSpan.FromSeconds(1),
            AutoReplenishment = true,
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
            QueueLimit = 10_000
        });

        public void ReplaceLimiter(int newRps)
        {
            var normalized = Math.Max(1, newRps);
            if (EffectiveRps == normalized)
                return;

            var old = Limiter;
            EffectiveRps = normalized;
            Limiter = CreateLimiter(normalized);
            old.Dispose();
        }

        public void Dispose() => Limiter.Dispose();
    }

    private readonly Lock _lock = new();
    private readonly TimeProvider _timeProvider;
    private readonly Dictionary<NikSmsRateCategory, CategoryBucket> _buckets;

    public AdaptiveRateLimiter(WorkerSettings? settings = null, TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        var s = settings ?? new WorkerSettings();
        _buckets = new Dictionary<NikSmsRateCategory, CategoryBucket>
        {
            [NikSmsRateCategory.Single] = new(s.SingleRps),
            [NikSmsRateCategory.Otp] = new(s.OtpRps),
            [NikSmsRateCategory.Group] = new(s.GroupRps),
            [NikSmsRateCategory.Ptp] = new(s.PtpRps),
            [NikSmsRateCategory.Inquiry] = new(s.InquiryRps)
        };
    }

    public async ValueTask AcquireAsync(NikSmsRateCategory category, CancellationToken cancellationToken = default)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            DateTimeOffset? cooldownUntil;
            TokenBucketRateLimiter limiter;

            lock (_lock)
            {
                var bucket = GetBucket(category);
                cooldownUntil = bucket.CooldownUntilUtc;
                limiter = bucket.Limiter;
            }

            var now = _timeProvider.GetUtcNow();
            if (cooldownUntil.HasValue && cooldownUntil.Value > now)
            {
                await Task.Delay(cooldownUntil.Value - now, _timeProvider, cancellationToken).ConfigureAwait(false);
                continue;
            }

            try
            {
                using var lease = await limiter.AcquireAsync(1, cancellationToken).ConfigureAwait(false);
                if (lease.IsAcquired)
                    return;
            }
            catch (ObjectDisposedException) when (!cancellationToken.IsCancellationRequested)
            {
                // Bucket was replaced concurrently by ApplyServerFeedback / UpdateLimits; retry with the new limiter.
            }

            await Task.Delay(TimeSpan.FromMilliseconds(50), _timeProvider, cancellationToken).ConfigureAwait(false);
        }
    }

    public void ApplyServerFeedback(NikSmsRateCategory category, int? serverLimit, int? retryAfterSeconds)
    {
        lock (_lock)
        {
            var bucket = GetBucket(category);

            if (retryAfterSeconds is > 0)
            {
                var targetCooldown = _timeProvider.GetUtcNow().AddSeconds(retryAfterSeconds.Value);
                if (!bucket.CooldownUntilUtc.HasValue || targetCooldown > bucket.CooldownUntilUtc.Value)
                    bucket.CooldownUntilUtc = targetCooldown;
            }

            if (serverLimit is > 0)
            {
                var adapted = Math.Max(1, (int)Math.Floor(serverLimit.Value * 0.90));
                bucket.ReplaceLimiter(adapted);
            }
        }
    }

    public void UpdateLimits(WorkerSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        lock (_lock)
        {
            UpdateBucket(NikSmsRateCategory.Single, settings.SingleRps);
            UpdateBucket(NikSmsRateCategory.Otp, settings.OtpRps);
            UpdateBucket(NikSmsRateCategory.Group, settings.GroupRps);
            UpdateBucket(NikSmsRateCategory.Ptp, settings.PtpRps);
            UpdateBucket(NikSmsRateCategory.Inquiry, settings.InquiryRps);
        }
    }

    public IReadOnlyDictionary<NikSmsRateCategory, RateCategorySnapshot> GetSnapshot()
    {
        lock (_lock)
        {
            var now = _timeProvider.GetUtcNow();
            return _buckets.ToDictionary(
                kvp => kvp.Key,
                kvp => new RateCategorySnapshot(
                    kvp.Key,
                    kvp.Value.ConfiguredRps,
                    kvp.Value.EffectiveRps,
                    kvp.Value.CooldownUntilUtc is { } cd && cd > now ? cd : null));
        }
    }

    private void UpdateBucket(NikSmsRateCategory category, int rps)
    {
        var bucket = GetBucket(category);
        var normalized = Math.Max(1, rps);
        bucket.ConfiguredRps = normalized;
        bucket.ReplaceLimiter(normalized);
    }

    private CategoryBucket GetBucket(NikSmsRateCategory category) =>
        _buckets.TryGetValue(category, out var bucket)
            ? bucket
            : throw new ArgumentOutOfRangeException(nameof(category), category, "Unsupported rate limit category.");

    public void Dispose()
    {
        lock (_lock)
        {
            foreach (var bucket in _buckets.Values)
            {
                bucket.Dispose();
            }
        }
    }
}
