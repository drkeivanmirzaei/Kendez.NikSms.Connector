using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NikSms.Connector.Host.Workers.Orchestration;
using NikSms.Connector.Host.Workers.Processors;
using NikSms.Connector.NikSmsClient.Abstractions;
using NikSms.Connector.NikSmsClient.Resilience;

namespace NikSms.Connector.Host.Workers;

public sealed class ConnectorWorkersHostedService(
    ConnectorRuntimeContext runtimeContext,
    WorkerOrchestrator orchestrator,
    OtpSendProcessor otpProcessor,
    BulkSendProcessor bulkProcessor,
    LeaseRecoveryProcessor recoveryProcessor,
    DeliverySyncProcessor deliveryProcessor,
    INikSmsApiClient apiClient,
    AccountCircuitBreaker circuitBreaker,
    RuntimeMetricsTracker metrics,
    ILogger<ConnectorWorkersHostedService> logger) : BackgroundService
{
    private readonly string _workerId = $"{Environment.MachineName}-{Environment.ProcessId}";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await orchestrator.InitializeFromConfigAsync(stoppingToken).ConfigureAwait(false);

        await Task.WhenAll(
            RunLoopAsync("OtpWorker", async ctx =>
            {
                var processed = await otpProcessor.ProcessOnceAsync(ctx, _workerId, stoppingToken).ConfigureAwait(false);
                return processed > 0 ? TimeSpan.FromMilliseconds(20) : TimeSpan.FromMilliseconds(150);
            }, stoppingToken),
            RunLoopAsync("BulkWorker", async ctx =>
            {
                var processed = await bulkProcessor.ProcessOnceAsync(ctx, _workerId, stoppingToken).ConfigureAwait(false);
                return processed > 0 ? TimeSpan.FromMilliseconds(50) : TimeSpan.FromMilliseconds(250);
            }, stoppingToken),
            RunLoopAsync("DeliveryWorker", async ctx =>
            {
                var processed = await deliveryProcessor.ProcessOnceAsync(ctx, stoppingToken).ConfigureAwait(false);
                return processed > 0 ? TimeSpan.FromMilliseconds(100) : TimeSpan.FromSeconds(5);
            }, stoppingToken),
            RunRecoveryAndPanelLoopAsync(stoppingToken)
        ).ConfigureAwait(false);
    }

    private async Task RunLoopAsync(
        string workerName,
        Func<RuntimeContextSnapshot, Task<TimeSpan>> tickAsync,
        CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = TimeSpan.FromSeconds(1);
            try
            {
                var ctx = await runtimeContext.TryGetSnapshotAsync(stoppingToken).ConfigureAwait(false);
                if (ctx is not null)
                {
                    delay = await tickAsync(ctx).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Unhandled error in {WorkerName} loop.", workerName);
                delay = TimeSpan.FromSeconds(2);
            }

            if (delay > TimeSpan.Zero)
            {
                await Task.Delay(delay, stoppingToken).ConfigureAwait(false);
            }
        }
    }

    private async Task RunRecoveryAndPanelLoopAsync(CancellationToken stoppingToken)
    {
        var lastPanelCheckUtc = DateTimeOffset.MinValue;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var ctx = await runtimeContext.TryGetSnapshotAsync(stoppingToken).ConfigureAwait(false);
                if (ctx is not null)
                {
                    await recoveryProcessor.ProcessRecoveryOnceAsync(ctx, _workerId, stoppingToken).ConfigureAwait(false);

                    if (circuitBreaker.GetState().IsOpen)
                    {
                        await recoveryProcessor.TryAutoRecoverCircuitBreakerAsync(ctx, stoppingToken).ConfigureAwait(false);
                    }
                    else if (DateTimeOffset.UtcNow - lastPanelCheckUtc >= TimeSpan.FromMinutes(5))
                    {
                        lastPanelCheckUtc = DateTimeOffset.UtcNow;
                        var credit = await apiClient.GetCreditAsync(ctx.Config.NikSms.ApiBaseUrl, ctx.ApiKey, stoppingToken).ConfigureAwait(false);
                        var expire = await apiClient.GetPanelExpireDateAsync(ctx.Config.NikSms.ApiBaseUrl, ctx.ApiKey, stoppingToken).ConfigureAwait(false);
                        metrics.UpdatePanelInfo(
                            credit.IsSuccess ? credit.Data?.Balance : null,
                            expire.IsSuccess ? expire.Data?.ExpiresAt : null);
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Unhandled error in LeaseRecoveryWorker loop.");
            }

            await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken).ConfigureAwait(false);
        }
    }
}
