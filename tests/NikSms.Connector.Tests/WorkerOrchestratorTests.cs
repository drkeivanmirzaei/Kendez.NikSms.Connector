using NikSms.Connector.Core.Enums;
using NikSms.Connector.Host.Workers.Orchestration;

namespace NikSms.Connector.Tests;

public sealed class WorkerOrchestratorTests
{
    [Fact]
    public async Task GracefulStop_EntersDrainingUntilInFlightCompletes()
    {
        var orchestrator = new WorkerOrchestrator();
        var inFlight = orchestrator.TrackInFlight(WorkerLane.Bulk);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var stopTask = orchestrator.StopLaneAsync(WorkerLane.Bulk, cts.Token);

        Assert.Equal(WorkerRunState.Draining, orchestrator.GetLaneState(WorkerLane.Bulk));
        Assert.False(orchestrator.ShouldProcess(WorkerLane.Bulk));
        Assert.False(stopTask.IsCompleted);

        inFlight.Dispose();
        await stopTask;

        Assert.Equal(WorkerRunState.Stopped, orchestrator.GetLaneState(WorkerLane.Bulk));
    }

    [Fact]
    public async Task AutoPauseAndClear_PreservesManuallyPausedOrStoppedLanes()
    {
        var orchestrator = new WorkerOrchestrator();
        await orchestrator.PauseLaneAsync(WorkerLane.Bulk, "manual pause");

        orchestrator.ApplyCircuitBreakerAutoPause("Credit exhausted");

        Assert.Equal(WorkerRunState.AutoPaused, orchestrator.GetLaneState(WorkerLane.Otp));
        Assert.Equal(WorkerRunState.Paused, orchestrator.GetLaneState(WorkerLane.Bulk));
        Assert.Equal(WorkerRunState.Running, orchestrator.GetLaneState(WorkerLane.Delivery));
        Assert.Equal(WorkerRunState.Running, orchestrator.GetLaneState(WorkerLane.Recovery));

        orchestrator.ClearCircuitBreakerAutoPause();

        Assert.Equal(WorkerRunState.Running, orchestrator.GetLaneState(WorkerLane.Otp));
        Assert.Equal(WorkerRunState.Paused, orchestrator.GetLaneState(WorkerLane.Bulk));
    }
}
