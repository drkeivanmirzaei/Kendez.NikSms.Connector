using NikSms.Connector.Core.Models;
using NikSms.Connector.NikSmsClient.Models;

namespace NikSms.Connector.NikSmsClient.RateLimiting;

public sealed record RateCategorySnapshot(
    NikSmsRateCategory Category,
    int ConfiguredRps,
    int EffectiveRps,
    DateTimeOffset? CooldownUntilUtc);

public interface IAdaptiveRateLimiter
{
    ValueTask AcquireAsync(NikSmsRateCategory category, CancellationToken cancellationToken = default);
    void ApplyServerFeedback(NikSmsRateCategory category, int? serverLimit, int? retryAfterSeconds);
    void UpdateLimits(WorkerSettings settings);
    IReadOnlyDictionary<NikSmsRateCategory, RateCategorySnapshot> GetSnapshot();
}
