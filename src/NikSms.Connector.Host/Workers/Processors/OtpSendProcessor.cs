using Microsoft.Extensions.Logging;
using NikSms.Connector.Core.Enums;
using NikSms.Connector.Data.Models;
using NikSms.Connector.Host.Workers.Batching;
using NikSms.Connector.Host.Workers.Orchestration;
using NikSms.Connector.NikSmsClient.Abstractions;
using NikSms.Connector.NikSmsClient.Models;
using NikSms.Connector.NikSmsClient.Resilience;
using NikSms.Connector.NikSmsClient.Validation;

namespace NikSms.Connector.Host.Workers.Processors;

public sealed class OtpSendProcessor(
    INikSmsApiClient apiClient,
    AccountCircuitBreaker circuitBreaker,
    WorkerOrchestrator orchestrator,
    RuntimeMetricsTracker metrics,
    ILogger<OtpSendProcessor> logger,
    TimeProvider? timeProvider = null)
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public async Task<int> ProcessOnceAsync(
        RuntimeContextSnapshot ctx,
        string workerId,
        CancellationToken cancellationToken = default)
    {
        if (!orchestrator.ShouldProcess(WorkerLane.Otp) || circuitBreaker.GetState().IsOpen)
            return 0;

        using var _ = orchestrator.TrackInFlight(WorkerLane.Otp);

        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        var batchSize = Math.Clamp(ctx.Config.Workers.OtpRps, 1, 50);

        var claimed = await ctx.Repository.ClaimPendingAsync(
            isOtp: true,
            batchSize: batchSize,
            workerId: workerId,
            leaseSeconds: ctx.Config.Workers.LeaseSeconds,
            nowUtc: nowUtc,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        if (claimed.Count == 0)
            return 0;

        var invalid = new List<OutboxFailedUpdate>();
        var valid = new List<ValidatedOutboxItem>();

        foreach (var row in claimed)
        {
            if (string.IsNullOrWhiteSpace(row.MessageText))
            {
                invalid.Add(new OutboxFailedUpdate(row.Id, "EMPTY_MESSAGE", "Message body is empty."));
                continue;
            }

            if (!PhoneNumberValidator.TryNormalizeIranMobile(row.RecipientPhone, out var normalized))
            {
                invalid.Add(new OutboxFailedUpdate(row.Id, "INVALID_PHONE", $"Invalid Iranian mobile number: '{row.RecipientPhone}'."));
                continue;
            }

            var messageId = string.IsNullOrWhiteSpace(row.NikSmsMessageId)
                ? Guid.NewGuid().ToString("D")
                : row.NikSmsMessageId;
            var sender = SenderNumberResolver.Resolve(row.SenderNumber, ctx.Config.NikSms);
            valid.Add(new ValidatedOutboxItem(row, normalized, sender, messageId));
        }

        if (invalid.Count > 0)
        {
            await ctx.Repository.MarkFailedAsync(invalid, nowUtc, cancellationToken).ConfigureAwait(false);
            metrics.RecordFailed(invalid.Count);
        }

        for (var i = 0; i < valid.Count; i++)
        {
            var item = valid[i];
            if (circuitBreaker.GetState().IsOpen)
            {
                await SendOutcomeHelper.RequeueWithoutPenaltyAsync(
                    ctx.Repository,
                    valid[i..],
                    nowUtc.AddSeconds(15),
                    "CIRCUIT_OPEN",
                    "Account circuit breaker opened; requeued pending OTP item.",
                    nowUtc,
                    cancellationToken).ConfigureAwait(false);
                break;
            }

            var req = new SingleSendRequest
            {
                ApiKey = ctx.ApiKey,
                SenderNumber = item.EffectiveSenderNumber,
                Phone = item.NormalizedPhone,
                MessageId = item.MessageId,
                Message = item.Message.MessageText
            };

            metrics.RecordApiRequest();
            var result = await apiClient.SendOtpAsync(ctx.Config.NikSms.ApiBaseUrl, req, cancellationToken).ConfigureAwait(false);

            await SendOutcomeHelper.ApplySendOutcomeAsync(
                ctx.Repository,
                [item],
                result,
                ctx.Config.Workers,
                circuitBreaker,
                orchestrator,
                metrics,
                logger,
                _timeProvider.GetUtcNow().UtcDateTime,
                cancellationToken).ConfigureAwait(false);
        }

        return claimed.Count;
    }
}
