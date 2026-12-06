using Microsoft.Extensions.Logging;
using NikSms.Connector.Core.Models;
using NikSms.Connector.Data.Abstractions;
using NikSms.Connector.Data.Models;
using NikSms.Connector.Host.Workers.Batching;
using NikSms.Connector.Host.Workers.Orchestration;
using NikSms.Connector.NikSmsClient.Models;
using NikSms.Connector.NikSmsClient.Resilience;

namespace NikSms.Connector.Host.Workers.Processors;

internal static class SendOutcomeHelper
{
    public const int MaxRetries = 8;

    public static TimeSpan ComputeBackoff(int nextRetryCount) =>
        TimeSpan.FromSeconds(Math.Min(300, Math.Pow(2, Math.Clamp(nextRetryCount, 1, 8)) * 2));

    public static async Task ApplySendOutcomeAsync(
        IOutboxRepository repo,
        IReadOnlyList<ValidatedOutboxItem> items,
        NikSmsApiResult<NikSmsSendResult> result,
        WorkerSettings workerSettings,
        AccountCircuitBreaker circuitBreaker,
        WorkerOrchestrator orchestrator,
        RuntimeMetricsTracker metrics,
        ILogger logger,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        if (items.Count == 0)
            return;

        switch (result.Outcome)
        {
            case NikSmsOutcomeKind.Success:
            {
                var delaySeconds = Math.Max(5, workerSettings.DeliveryInitialDelaySeconds);
                var opId = result.Data?.OperationId;
                var sentUpdates = items.Select((item, idx) =>
                {
                    var confirmedId = result.Data?.MessageIds is { Count: > 0 } ids && idx < ids.Count && !string.IsNullOrWhiteSpace(ids[idx])
                        ? ids[idx]
                        : item.MessageId;
                    return new OutboxSentUpdate(
                        item.Message.Id,
                        confirmedId,
                        opId,
                        nowUtc,
                        nowUtc.AddSeconds(delaySeconds));
                });

                await repo.MarkSentAsync(sentUpdates, nowUtc, cancellationToken).ConfigureAwait(false);
                metrics.RecordSmsSent(items.Count);
                break;
            }

            case NikSmsOutcomeKind.AccountBlocked:
            {
                if (circuitBreaker.TryTripFromResult(result))
                {
                    var breakerState = circuitBreaker.GetState();
                    orchestrator.ApplyCircuitBreakerAutoPause(breakerState.ReasonFa);
                    logger.LogWarning("Circuit breaker opened ({Code}): {Reason}", breakerState.ReasonCode, breakerState.ReasonEn);
                }

                await RequeueWithoutPenaltyAsync(
                    repo,
                    items,
                    nowUtc.AddSeconds(15),
                    result.ErrorCode ?? result.BlockType.ToString(),
                    result.ErrorMessage ?? "Account temporarily blocked.",
                    nowUtc,
                    cancellationToken).ConfigureAwait(false);
                break;
            }

            case NikSmsOutcomeKind.RateLimited:
            {
                var delay = Math.Max(1, result.RetryAfterSeconds ?? 1);
                await RequeueWithoutPenaltyAsync(
                    repo,
                    items,
                    nowUtc.AddSeconds(delay),
                    result.ErrorCode ?? "RATE_LIMITED",
                    result.ErrorMessage ?? "Rate limit exceeded.",
                    nowUtc,
                    cancellationToken).ConfigureAwait(false);
                break;
            }

            case NikSmsOutcomeKind.PendingFilter:
            {
                await MarkRetryOrFailAsync(
                    repo,
                    items,
                    TimeSpan.FromSeconds(60),
                    result.ErrorCode ?? "PENDING_FILTER",
                    result.ErrorMessage ?? "Message is waiting for filter review.",
                    metrics,
                    nowUtc,
                    cancellationToken).ConfigureAwait(false);
                break;
            }

            case NikSmsOutcomeKind.TransientError:
            {
                await MarkRetryOrFailAsync(
                    repo,
                    items,
                    backoffOverride: null,
                    result.ErrorCode ?? "TRANSIENT_ERROR",
                    result.ErrorMessage ?? "Transient NikSms API error.",
                    metrics,
                    nowUtc,
                    cancellationToken).ConfigureAwait(false);
                break;
            }

            default:
            {
                var failed = items.Select(item => new OutboxFailedUpdate(
                    item.Message.Id,
                    result.ErrorCode ?? result.MessageStatus?.ToString() ?? "REJECTED",
                    result.ErrorMessage ?? "Message rejected by NikSms."));

                await repo.MarkFailedAsync(failed, nowUtc, cancellationToken).ConfigureAwait(false);
                metrics.RecordFailed(items.Count);
                break;
            }
        }
    }

    public static Task RequeueWithoutPenaltyAsync(
        IOutboxRepository repo,
        IReadOnlyList<ValidatedOutboxItem> items,
        DateTime nextRetryAtUtc,
        string errorCode,
        string errorMessage,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        var updates = items.Select(item => new OutboxRetryUpdate(
            item.Message.Id,
            item.Message.RetryCount,
            nextRetryAtUtc,
            errorCode,
            errorMessage));

        return repo.MarkRetryAsync(updates, nowUtc, cancellationToken);
    }

    private static async Task MarkRetryOrFailAsync(
        IOutboxRepository repo,
        IReadOnlyList<ValidatedOutboxItem> items,
        TimeSpan? backoffOverride,
        string errorCode,
        string errorMessage,
        RuntimeMetricsTracker metrics,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        var retries = new List<OutboxRetryUpdate>();
        var failures = new List<OutboxFailedUpdate>();

        foreach (var item in items)
        {
            var nextCount = item.Message.RetryCount + 1;
            if (nextCount > MaxRetries)
            {
                failures.Add(new OutboxFailedUpdate(item.Message.Id, errorCode, $"Max retries reached: {errorMessage}"));
            }
            else
            {
                var delay = backoffOverride ?? ComputeBackoff(nextCount);
                retries.Add(new OutboxRetryUpdate(item.Message.Id, nextCount, nowUtc.Add(delay), errorCode, errorMessage));
            }
        }

        if (retries.Count > 0)
            await repo.MarkRetryAsync(retries, nowUtc, cancellationToken).ConfigureAwait(false);

        if (failures.Count > 0)
        {
            await repo.MarkFailedAsync(failures, nowUtc, cancellationToken).ConfigureAwait(false);
            metrics.RecordFailed(failures.Count);
        }
    }
}
