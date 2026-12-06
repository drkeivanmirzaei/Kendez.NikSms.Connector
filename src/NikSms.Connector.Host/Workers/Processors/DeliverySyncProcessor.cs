using NikSms.Connector.Core.Enums;
using NikSms.Connector.Data.Models;
using NikSms.Connector.Host.Workers.Orchestration;
using NikSms.Connector.NikSmsClient.Abstractions;
using NikSms.Connector.NikSmsClient.Models;

namespace NikSms.Connector.Host.Workers.Processors;

public sealed class DeliverySyncProcessor(
    INikSmsApiClient apiClient,
    WorkerOrchestrator orchestrator,
    RuntimeMetricsTracker metrics,
    TimeProvider? timeProvider = null)
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public async Task<int> ProcessOnceAsync(
        RuntimeContextSnapshot ctx,
        CancellationToken cancellationToken = default)
    {
        if (!orchestrator.ShouldProcess(WorkerLane.Delivery))
            return 0;

        using var _ = orchestrator.TrackInFlight(WorkerLane.Delivery);

        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        var batchSize = Math.Clamp(ctx.Config.Workers.StatusBatchSize, 1, 100);

        var dueRows = await ctx.Repository.GetDueForDeliveryCheckAsync(batchSize, nowUtc, cancellationToken)
            .ConfigureAwait(false);

        if (dueRows.Count == 0)
            return 0;

        var messageIds = dueRows
            .Select(r => r.NikSmsMessageId!)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (messageIds.Length == 0)
            return 0;

        metrics.RecordApiRequest();
        var statusResult = await apiClient.GetSmsStatusAsync(
            ctx.Config.NikSms.ApiBaseUrl,
            new SmsStatusBatchRequest { ApiKey = ctx.ApiKey, MessageIds = messageIds },
            cancellationToken).ConfigureAwait(false);

        if (!statusResult.IsSuccess || statusResult.Data is null)
            return 0;

        var lookup = statusResult.Data.ToDictionary(i => i.MessageId, i => i.Status, StringComparer.OrdinalIgnoreCase);
        var updates = new List<OutboxDeliveryUpdate>(dueRows.Count);
        var deliveredCount = 0;

        foreach (var row in dueRows)
        {
            if (row.NikSmsMessageId is null || !lookup.TryGetValue(row.NikSmsMessageId, out var code))
            {
                var nextCheck = ComputeNextDeliveryCheck(row.SentAt ?? row.CreatedAt, nowUtc, ctx.Config.Workers.DeliveryMaxTtlHours);
                updates.Add(new OutboxDeliveryUpdate(
                    row.Id,
                    OutboxState.Sent,
                    row.DeliveryStatusCode,
                    row.DeliveryStatusText,
                    nextCheck,
                    null));
                continue;
            }

            var info = NikSmsDeliveryStatusInfo.Resolve(code);
            var text = info.GetDescription(ctx.Config.UiLanguage);

            if (info.IsTerminal)
            {
                var newState = info.IsDelivered ? OutboxState.Delivered : OutboxState.Undelivered;
                if (info.IsDelivered)
                    deliveredCount++;

                updates.Add(new OutboxDeliveryUpdate(
                    row.Id,
                    newState,
                    code,
                    text,
                    null,
                    info.IsDelivered ? nowUtc : null));
            }
            else
            {
                var nextCheck = ComputeNextDeliveryCheck(row.SentAt ?? row.CreatedAt, nowUtc, ctx.Config.Workers.DeliveryMaxTtlHours);
                updates.Add(new OutboxDeliveryUpdate(
                    row.Id,
                    OutboxState.Sent,
                    code,
                    text,
                    nextCheck,
                    null));
            }
        }

        if (updates.Count > 0)
        {
            await ctx.Repository.MarkDeliveryUpdatesAsync(updates, nowUtc, cancellationToken).ConfigureAwait(false);
        }

        if (deliveredCount > 0)
            metrics.RecordDelivered(deliveredCount);

        return dueRows.Count;
    }

    public static DateTime ComputeNextDeliveryCheck(DateTime sentAtUtc, DateTime nowUtc, int maxTtlHours)
    {
        var age = nowUtc - sentAtUtc;
        if (age.TotalHours >= Math.Max(1, maxTtlHours))
        {
            // Stop polling cleanly after TTL expires without returning null (null means immediately due).
            return nowUtc.AddYears(5);
        }

        var delay = age.TotalMinutes switch
        {
            < 2 => TimeSpan.FromSeconds(30),
            < 10 => TimeSpan.FromMinutes(2),
            < 60 => TimeSpan.FromMinutes(10),
            < 360 => TimeSpan.FromMinutes(30),
            _ => TimeSpan.FromHours(2)
        };

        return nowUtc.Add(delay);
    }
}
