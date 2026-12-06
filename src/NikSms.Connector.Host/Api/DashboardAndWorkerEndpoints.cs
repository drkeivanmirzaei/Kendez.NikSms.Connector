using System.Text.Json;
using NikSms.Connector.Core.Configuration;
using NikSms.Connector.Core.Enums;
using NikSms.Connector.Data.Dialects;
using NikSms.Connector.Data.Models;
using NikSms.Connector.Host.Security;
using NikSms.Connector.Host.Workers.Orchestration;
using NikSms.Connector.NikSmsClient.RateLimiting;
using NikSms.Connector.NikSmsClient.Resilience;

namespace NikSms.Connector.Host.Api;

public static class DashboardAndWorkerEndpoints
{
    public static IEndpointRouteBuilder MapDashboardAndWorkerEndpoints(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/api/admin").AddEndpointFilter(new AdminAuthEndpointFilter());

        admin.MapGet("/dashboard", async (
            IConfigStore configStore,
            ConnectorRuntimeContext runtimeContext,
            DbDialectFactory dialectFactory,
            AccountCircuitBreaker circuitBreaker,
            WorkerOrchestrator orchestrator,
            IAdaptiveRateLimiter rateLimiter,
            RuntimeMetricsTracker metrics,
            CancellationToken ct) =>
        {
            var snapshot = await BuildDashboardSnapshotAsync(
                configStore, runtimeContext, dialectFactory, circuitBreaker, orchestrator, rateLimiter, metrics, ct)
                .ConfigureAwait(false);
            return Results.Ok(snapshot);
        });

        admin.MapPost("/workers/start", (HttpContext ctx, WorkerOrchestrator orchestrator, CancellationToken ct) =>
            ControlWorkersAsync(ctx, (lane, c) => lane.HasValue ? orchestrator.StartLaneAsync(lane.Value, c) : orchestrator.StartAllAsync(c), orchestrator, ct));

        admin.MapPost("/workers/resume", (HttpContext ctx, WorkerOrchestrator orchestrator, CancellationToken ct) =>
            ControlWorkersAsync(ctx, (lane, c) => lane.HasValue ? orchestrator.ResumeLaneAsync(lane.Value, c) : orchestrator.ResumeAllAsync(c), orchestrator, ct));

        admin.MapPost("/workers/pause", (HttpContext ctx, WorkerOrchestrator orchestrator, CancellationToken ct) =>
            ControlWorkersAsync(ctx, (lane, c) => lane.HasValue ? orchestrator.PauseLaneAsync(lane.Value, "Paused from admin panel", c) : orchestrator.PauseAllAsync(c), orchestrator, ct));

        admin.MapPost("/workers/stop", (HttpContext ctx, WorkerOrchestrator orchestrator, CancellationToken ct) =>
            ControlWorkersAsync(ctx, (lane, c) => lane.HasValue ? orchestrator.StopLaneAsync(lane.Value, c) : orchestrator.StopAllAsync(c), orchestrator, ct));

        admin.MapPost("/circuit-breaker/reset", (
            AccountCircuitBreaker circuitBreaker,
            WorkerOrchestrator orchestrator) =>
        {
            circuitBreaker.Reset();
            orchestrator.ClearCircuitBreakerAutoPause();
            return Results.Ok(new
            {
                circuitBreaker = circuitBreaker.GetState(),
                lanes = orchestrator.GetLaneSnapshots()
            });
        });

        return app;
    }

    internal static async Task<DashboardResponse> BuildDashboardSnapshotAsync(
        IConfigStore configStore,
        ConnectorRuntimeContext runtimeContext,
        DbDialectFactory dialectFactory,
        AccountCircuitBreaker circuitBreaker,
        WorkerOrchestrator orchestrator,
        IAdaptiveRateLimiter rateLimiter,
        RuntimeMetricsTracker metrics,
        CancellationToken ct)
    {
        var cfg = await configStore.LoadAsync(ct).ConfigureAwait(false);
        var runtime = await runtimeContext.TryGetSnapshotAsync(ct).ConfigureAwait(false);

        OutboxQueueStats? queueStats = null;
        if (runtime is not null)
        {
            try
            {
                queueStats = await runtime.Repository.GetQueueStatsAsync(ct).ConfigureAwait(false);
            }
            catch
            {
                queueStats = null;
            }
        }

        var qualifiedTable = dialectFactory.Resolve(cfg.Database.Engine)
            .FormatTableName(cfg.Database.SchemaName, cfg.Database.TableName);

        return new DashboardResponse(
            cfg.IsSetupCompleted,
            cfg.UiLanguage,
            cfg.Database.Engine,
            qualifiedTable,
            circuitBreaker.GetState(),
            orchestrator.GetLaneSnapshots(),
            rateLimiter.GetSnapshot(),
            metrics.GetSnapshot(),
            queueStats);
    }

    internal static async Task<T?> ReadOptionalJsonAsync<T>(HttpRequest request, CancellationToken ct)
    {
        if (request.ContentLength == 0 || request.ContentType is null)
            return default;

        try
        {
            return await request.ReadFromJsonAsync<T>(ct).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            return default;
        }
    }

    private static async Task<IResult> ControlWorkersAsync(
        HttpContext httpContext,
        Func<WorkerLane?, CancellationToken, Task> action,
        WorkerOrchestrator orchestrator,
        CancellationToken ct)
    {
        var body = await ReadOptionalJsonAsync<WorkerControlRequest>(httpContext.Request, ct).ConfigureAwait(false);
        await action(body?.Lane, ct).ConfigureAwait(false);
        return Results.Ok(new { lanes = orchestrator.GetLaneSnapshots() });
    }
}
