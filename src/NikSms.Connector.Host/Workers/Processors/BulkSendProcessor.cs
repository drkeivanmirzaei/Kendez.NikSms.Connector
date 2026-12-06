using Microsoft.Extensions.Logging;
using NikSms.Connector.Core.Enums;
using NikSms.Connector.Data.Models;
using NikSms.Connector.Host.Workers.Batching;
using NikSms.Connector.Host.Workers.Orchestration;
using NikSms.Connector.NikSmsClient.Abstractions;
using NikSms.Connector.NikSmsClient.Models;
using NikSms.Connector.NikSmsClient.Resilience;

namespace NikSms.Connector.Host.Workers.Processors;

public sealed class BulkSendProcessor(
    INikSmsApiClient apiClient,
    AccountCircuitBreaker circuitBreaker,
    WorkerOrchestrator orchestrator,
    RuntimeMetricsTracker metrics,
    ILogger<BulkSendProcessor> logger,
    TimeProvider? timeProvider = null)
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public async Task<int> ProcessOnceAsync(
        RuntimeContextSnapshot ctx,
        string workerId,
        CancellationToken cancellationToken = default)
    {
        if (!orchestrator.ShouldProcess(WorkerLane.Bulk) || circuitBreaker.GetState().IsOpen)
            return 0;

        using var _ = orchestrator.TrackInFlight(WorkerLane.Bulk);

        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        var claimSize = Math.Clamp(ctx.Config.Workers.GroupBatchSize * 2, 20, 200);

        var claimed = await ctx.Repository.ClaimPendingAsync(
            isOtp: false,
            batchSize: claimSize,
            workerId: workerId,
            leaseSeconds: ctx.Config.Workers.LeaseSeconds,
            nowUtc: nowUtc,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        if (claimed.Count == 0)
            return 0;

        var plan = SmartBatchCoalescer.Coalesce(
            claimed,
            ctx.Config.NikSms,
            ctx.Config.Workers.GroupBatchSize,
            ctx.Config.Workers.PtpBatchSize);

        if (plan.InvalidItems.Count > 0)
        {
            var failedUpdates = plan.InvalidItems.Select(x =>
                new OutboxFailedUpdate(x.Message.Id, x.ErrorCode, x.ErrorMessage));
            await ctx.Repository.MarkFailedAsync(failedUpdates, nowUtc, cancellationToken).ConfigureAwait(false);
            metrics.RecordFailed(plan.InvalidItems.Count);
        }

        var dispatchUnits = new List<Func<Task>>(
            plan.GroupBatches.Count + plan.PtpBatches.Count + plan.SingleItems.Count);

        var remaining = new Queue<IReadOnlyList<ValidatedOutboxItem>>();

        foreach (var group in plan.GroupBatches)
        {
            remaining.Enqueue(group.Items);
            dispatchUnits.Add(async () =>
            {
                metrics.RecordApiRequest();
                var req = new GroupSendRequest
                {
                    ApiKey = ctx.ApiKey,
                    SenderNumber = group.EffectiveSenderNumber,
                    Message = group.MessageText,
                    Recipients = group.Items.Select(i => new GroupRecipientItem
                    {
                        Phone = i.NormalizedPhone,
                        MessageId = i.MessageId
                    }).ToArray()
                };
                var res = await apiClient.SendGroupAsync(ctx.Config.NikSms.ApiBaseUrl, req, cancellationToken).ConfigureAwait(false);
                await SendOutcomeHelper.ApplySendOutcomeAsync(
                    ctx.Repository, group.Items, res, ctx.Config.Workers,
                    circuitBreaker, orchestrator, metrics, logger, _timeProvider.GetUtcNow().UtcDateTime, cancellationToken).ConfigureAwait(false);
            });
        }

        foreach (var ptp in plan.PtpBatches)
        {
            remaining.Enqueue(ptp.Items);
            dispatchUnits.Add(async () =>
            {
                metrics.RecordApiRequest();
                var req = new PtpSendRequest
                {
                    ApiKey = ctx.ApiKey,
                    SenderNumber = ptp.EffectiveSenderNumber,
                    Recipients = ptp.Items.Select(i => new PtpRecipientItem
                    {
                        Phone = i.NormalizedPhone,
                        Message = i.Message.MessageText,
                        MessageId = i.MessageId
                    }).ToArray()
                };
                var res = await apiClient.SendPtpAsync(ctx.Config.NikSms.ApiBaseUrl, req, cancellationToken).ConfigureAwait(false);
                await SendOutcomeHelper.ApplySendOutcomeAsync(
                    ctx.Repository, ptp.Items, res, ctx.Config.Workers,
                    circuitBreaker, orchestrator, metrics, logger, _timeProvider.GetUtcNow().UtcDateTime, cancellationToken).ConfigureAwait(false);
            });
        }

        foreach (var single in plan.SingleItems)
        {
            IReadOnlyList<ValidatedOutboxItem> singleList = [single.Item];
            remaining.Enqueue(singleList);
            dispatchUnits.Add(async () =>
            {
                metrics.RecordApiRequest();
                var req = new SingleSendRequest
                {
                    ApiKey = ctx.ApiKey,
                    SenderNumber = single.EffectiveSenderNumber,
                    Phone = single.Item.NormalizedPhone,
                    MessageId = single.Item.MessageId,
                    Message = single.Item.Message.MessageText
                };
                var res = await apiClient.SendSingleAsync(ctx.Config.NikSms.ApiBaseUrl, req, cancellationToken).ConfigureAwait(false);
                await SendOutcomeHelper.ApplySendOutcomeAsync(
                    ctx.Repository, singleList, res, ctx.Config.Workers,
                    circuitBreaker, orchestrator, metrics, logger, _timeProvider.GetUtcNow().UtcDateTime, cancellationToken).ConfigureAwait(false);
            });
        }

        foreach (var unit in dispatchUnits)
        {
            var itemsForUnit = remaining.Dequeue();
            if (circuitBreaker.GetState().IsOpen)
            {
                var unsent = new List<ValidatedOutboxItem>(itemsForUnit);
                while (remaining.Count > 0)
                    unsent.AddRange(remaining.Dequeue());

                await SendOutcomeHelper.RequeueWithoutPenaltyAsync(
                    ctx.Repository,
                    unsent,
                    _timeProvider.GetUtcNow().UtcDateTime.AddSeconds(15),
                    "CIRCUIT_OPEN",
                    "Account circuit breaker opened; requeued batch.",
                    _timeProvider.GetUtcNow().UtcDateTime,
                    cancellationToken).ConfigureAwait(false);
                break;
            }

            await unit().ConfigureAwait(false);
        }

        return claimed.Count;
    }
}
