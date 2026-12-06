using Microsoft.Extensions.Logging;
using NikSms.Connector.Core.Enums;
using NikSms.Connector.Data.Models;
using NikSms.Connector.Host.Workers.Orchestration;
using NikSms.Connector.NikSmsClient.Abstractions;
using NikSms.Connector.NikSmsClient.Models;
using NikSms.Connector.NikSmsClient.Resilience;

namespace NikSms.Connector.Host.Workers.Processors;

public sealed class LeaseRecoveryProcessor(
    INikSmsApiClient apiClient,
    AccountCircuitBreaker circuitBreaker,
    WorkerOrchestrator orchestrator,
    RuntimeMetricsTracker metrics,
    ILogger<LeaseRecoveryProcessor> logger,
    TimeProvider? timeProvider = null)
{
    private static readonly TimeSpan CrashConfirmGraceWindow = TimeSpan.FromMinutes(2);
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public async Task<int> ProcessRecoveryOnceAsync(
        RuntimeContextSnapshot ctx,
        string workerId,
        CancellationToken cancellationToken = default)
    {
        if (!orchestrator.ShouldProcess(WorkerLane.Recovery))
            return 0;

        using var _ = orchestrator.TrackInFlight(WorkerLane.Recovery);

        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        var batchSize = Math.Clamp(ctx.Config.Workers.StatusBatchSize, 10, 100);

        var recoveredRows = await ctx.Repository.ClaimExpiredProcessingAsync(
            batchSize: batchSize,
            workerId: workerId,
            leaseSeconds: ctx.Config.Workers.LeaseSeconds,
            nowUtc: nowUtc,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        if (recoveredRows.Count == 0)
            return 0;

        var withoutId = recoveredRows.Where(r => string.IsNullOrWhiteSpace(r.NikSmsMessageId)).ToList();
        var withId = recoveredRows.Where(r => !string.IsNullOrWhiteSpace(r.NikSmsMessageId)).ToList();

        if (withoutId.Count > 0)
        {
            await ctx.Repository.MarkRetryAsync(
                withoutId.Select(r => new OutboxRetryUpdate(r.Id, r.RetryCount, nowUtc, "MISSING_MSG_ID", "Recovered lease without message ID.")),
                nowUtc,
                cancellationToken).ConfigureAwait(false);
        }

        if (withId.Count == 0)
            return recoveredRows.Count;

        var statusLookup = new Dictionary<string, byte>(StringComparer.OrdinalIgnoreCase);

        foreach (var chunk in withId.Chunk(Math.Clamp(ctx.Config.Workers.StatusBatchSize, 1, 100)))
        {
            metrics.RecordApiRequest();
            var statusResult = await apiClient.GetSmsStatusAsync(
                ctx.Config.NikSms.ApiBaseUrl,
                new SmsStatusBatchRequest
                {
                    ApiKey = ctx.ApiKey,
                    MessageIds = chunk.Select(r => r.NikSmsMessageId!).ToArray()
                },
                cancellationToken).ConfigureAwait(false);

            if (!statusResult.IsSuccess)
            {
                await ctx.Repository.MarkRetryAsync(
                    chunk.Select(r => new OutboxRetryUpdate(
                        r.Id,
                        r.RetryCount,
                        nowUtc.AddSeconds(15),
                        statusResult.ErrorCode ?? "RECOVERY_STATUS_ERROR",
                        statusResult.ErrorMessage ?? "Failed to query status during lease recovery.")),
                    nowUtc,
                    cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (statusResult.Data is not null)
            {
                foreach (var item in statusResult.Data)
                {
                    statusLookup[item.MessageId] = item.Status;
                }
            }
        }

        var sentUpdates = new List<OutboxSentUpdate>();
        var terminalDeliveryUpdates = new List<OutboxDeliveryUpdate>();
        var retryUpdates = new List<OutboxRetryUpdate>();

        foreach (var row in withId)
        {
            if (statusLookup.TryGetValue(row.NikSmsMessageId!, out var code) && code != (byte)NikSmsDeliveryStatus.NotFound)
            {
                // Confirmed in NikSms — transition without re-sending (prevents duplicates).
                var info = NikSmsDeliveryStatusInfo.Resolve(code);
                var delaySeconds = Math.Max(5, ctx.Config.Workers.DeliveryInitialDelaySeconds);
                sentUpdates.Add(new OutboxSentUpdate(
                    row.Id,
                    row.NikSmsMessageId!,
                    row.NikSmsOperationId,
                    nowUtc,
                    nowUtc.AddSeconds(delaySeconds)));

                if (info.IsTerminal)
                {
                    var state = info.IsDelivered ? OutboxState.Delivered : OutboxState.Undelivered;
                    terminalDeliveryUpdates.Add(new OutboxDeliveryUpdate(
                        row.Id,
                        state,
                        code,
                        info.GetDescription(ctx.Config.UiLanguage),
                        null,
                        info.IsDelivered ? nowUtc : null));

                    if (info.IsDelivered)
                        metrics.RecordDelivered(1);
                }
                continue;
            }

            var age = nowUtc - (row.UpdatedAt ?? row.CreatedAt);
            if (age >= CrashConfirmGraceWindow)
            {
                retryUpdates.Add(new OutboxRetryUpdate(
                    row.Id,
                    row.RetryCount,
                    nowUtc,
                    "LEASE_EXPIRED_REQUEUE",
                    "Lease expired without NikSms registration after grace window; queued for retry."));
            }
        }

        if (sentUpdates.Count > 0)
        {
            await ctx.Repository.MarkSentAsync(sentUpdates, nowUtc, cancellationToken).ConfigureAwait(false);
            metrics.RecordSmsSent(sentUpdates.Count);
        }

        if (terminalDeliveryUpdates.Count > 0)
        {
            await ctx.Repository.MarkDeliveryUpdatesAsync(terminalDeliveryUpdates, nowUtc, cancellationToken).ConfigureAwait(false);
        }

        if (retryUpdates.Count > 0)
        {
            await ctx.Repository.MarkRetryAsync(retryUpdates, nowUtc, cancellationToken).ConfigureAwait(false);
        }

        if (sentUpdates.Count > 0 || retryUpdates.Count > 0)
        {
            logger.LogInformation(
                "Lease recovery finished: confirmed={ConfirmedCount}, requeued={RequeuedCount}",
                sentUpdates.Count,
                retryUpdates.Count);
        }

        return recoveredRows.Count;
    }

    public async Task<bool> TryAutoRecoverCircuitBreakerAsync(
        RuntimeContextSnapshot ctx,
        CancellationToken cancellationToken = default)
    {
        var state = circuitBreaker.GetState();
        if (!state.IsOpen)
            return false;

        if (state.CanAutoRecoverByCreditCheck)
        {
            metrics.RecordApiRequest();
            var credit = await apiClient.GetCreditAsync(ctx.Config.NikSms.ApiBaseUrl, ctx.ApiKey, cancellationToken).ConfigureAwait(false);
            if (credit.IsSuccess && credit.Data is not null)
            {
                metrics.UpdatePanelInfo(credit.Data.Balance, null);
                if (credit.Data.Balance > 0)
                {
                    circuitBreaker.Reset();
                    orchestrator.ClearCircuitBreakerAutoPause();
                    logger.LogInformation("Panel credit replenished ({Balance}); auto-resumed paused lanes.", credit.Data.Balance);
                    return true;
                }
            }
        }

        if (state.CanAutoRecoverByExpiryCheck)
        {
            metrics.RecordApiRequest();
            var exp = await apiClient.GetPanelExpireDateAsync(ctx.Config.NikSms.ApiBaseUrl, ctx.ApiKey, cancellationToken).ConfigureAwait(false);
            if (exp.IsSuccess && exp.Data is not null)
            {
                metrics.UpdatePanelInfo(null, exp.Data.ExpiresAt);
                if (exp.Data.ExpiresAt.ToUniversalTime() > _timeProvider.GetUtcNow().UtcDateTime)
                {
                    circuitBreaker.Reset();
                    orchestrator.ClearCircuitBreakerAutoPause();
                    logger.LogInformation("Panel subscription extended to {ExpiresAt}; auto-resumed paused lanes.", exp.Data.ExpiresAt);
                    return true;
                }
            }
        }

        return false;
    }
}
