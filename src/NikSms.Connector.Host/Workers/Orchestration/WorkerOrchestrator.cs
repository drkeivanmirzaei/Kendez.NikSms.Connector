using NikSms.Connector.Core.Configuration;
using NikSms.Connector.Core.Enums;

namespace NikSms.Connector.Host.Workers.Orchestration;

public sealed record WorkerLaneSnapshot(
    WorkerLane Lane,
    WorkerRunState State,
    int InFlightCount,
    string? Note);

/// <summary>
/// Controls runtime execution state (Running, Paused, Draining, Stopped, AutoPaused) for each worker lane.
/// </summary>
public sealed class WorkerOrchestrator
{
    private sealed class LaneRuntime
    {
        public WorkerRunState State = WorkerRunState.Running;
        public int InFlightCount;
        public string? Note;
        public TaskCompletionSource? DrainWaiter;
    }

    private readonly Lock _lock = new();
    private readonly IConfigStore? _configStore;
    private readonly Dictionary<WorkerLane, LaneRuntime> _lanes = new()
    {
        [WorkerLane.Otp] = new(),
        [WorkerLane.Bulk] = new(),
        [WorkerLane.Delivery] = new(),
        [WorkerLane.Recovery] = new()
    };

    public WorkerOrchestrator(IConfigStore? configStore = null)
    {
        _configStore = configStore;
    }

    public async Task InitializeFromConfigAsync(CancellationToken cancellationToken = default)
    {
        if (_configStore is null)
            return;

        var config = await _configStore.LoadAsync(cancellationToken).ConfigureAwait(false);
        lock (_lock)
        {
            foreach (var (lane, desired) in config.WorkerDesiredStates)
            {
                if (_lanes.TryGetValue(lane, out var runtime))
                {
                    runtime.State = desired is WorkerRunState.Draining or WorkerRunState.AutoPaused
                        ? WorkerRunState.Running
                        : desired;
                }
            }
        }
    }

    public bool ShouldProcess(WorkerLane lane)
    {
        lock (_lock)
        {
            return GetRuntime(lane).State == WorkerRunState.Running;
        }
    }

    public WorkerRunState GetLaneState(WorkerLane lane)
    {
        lock (_lock)
        {
            return GetRuntime(lane).State;
        }
    }

    public IDisposable TrackInFlight(WorkerLane lane)
    {
        lock (_lock)
        {
            GetRuntime(lane).InFlightCount++;
        }
        return new InFlightScope(this, lane);
    }

    public async Task StartLaneAsync(WorkerLane lane, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            var rt = GetRuntime(lane);
            rt.State = WorkerRunState.Running;
            rt.Note = null;
            rt.DrainWaiter?.TrySetCanceled();
            rt.DrainWaiter = null;
        }
        await PersistDesiredStateAsync(lane, WorkerRunState.Running, cancellationToken).ConfigureAwait(false);
    }

    public async Task PauseLaneAsync(WorkerLane lane, string? note = null, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            var rt = GetRuntime(lane);
            rt.State = WorkerRunState.Paused;
            rt.Note = note;
        }
        await PersistDesiredStateAsync(lane, WorkerRunState.Paused, cancellationToken).ConfigureAwait(false);
    }

    public Task ResumeLaneAsync(WorkerLane lane, CancellationToken cancellationToken = default) =>
        StartLaneAsync(lane, cancellationToken);

    public async Task StopLaneAsync(WorkerLane lane, CancellationToken cancellationToken = default)
    {
        Task? waitTask = null;

        lock (_lock)
        {
            var rt = GetRuntime(lane);
            if (rt.InFlightCount == 0)
            {
                rt.State = WorkerRunState.Stopped;
                rt.Note = null;
            }
            else
            {
                rt.State = WorkerRunState.Draining;
                rt.DrainWaiter ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                waitTask = rt.DrainWaiter.Task;
            }
        }

        if (waitTask is not null)
        {
            await waitTask.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        await PersistDesiredStateAsync(lane, WorkerRunState.Stopped, cancellationToken).ConfigureAwait(false);
    }

    public Task StartAllAsync(CancellationToken cancellationToken = default) =>
        ForEachLaneAsync(lane => StartLaneAsync(lane, cancellationToken));

    public Task PauseAllAsync(CancellationToken cancellationToken = default) =>
        ForEachLaneAsync(lane => PauseLaneAsync(lane, null, cancellationToken));

    public Task ResumeAllAsync(CancellationToken cancellationToken = default) =>
        StartAllAsync(cancellationToken);

    public Task StopAllAsync(CancellationToken cancellationToken = default) =>
        ForEachLaneAsync(lane => StopLaneAsync(lane, cancellationToken));

    public void ApplyCircuitBreakerAutoPause(string reason)
    {
        lock (_lock)
        {
            foreach (var lane in new[] { WorkerLane.Otp, WorkerLane.Bulk })
            {
                var rt = GetRuntime(lane);
                if (rt.State == WorkerRunState.Running)
                {
                    rt.State = WorkerRunState.AutoPaused;
                    rt.Note = reason;
                }
            }
        }
    }

    public void ClearCircuitBreakerAutoPause()
    {
        lock (_lock)
        {
            foreach (var rt in _lanes.Values)
            {
                if (rt.State == WorkerRunState.AutoPaused)
                {
                    rt.State = WorkerRunState.Running;
                    rt.Note = null;
                }
            }
        }
    }

    public IReadOnlyList<WorkerLaneSnapshot> GetLaneSnapshots()
    {
        lock (_lock)
        {
            return _lanes
                .OrderBy(k => (int)k.Key)
                .Select(k => new WorkerLaneSnapshot(k.Key, k.Value.State, k.Value.InFlightCount, k.Value.Note))
                .ToList();
        }
    }

    private void ReleaseInFlight(WorkerLane lane)
    {
        lock (_lock)
        {
            var rt = GetRuntime(lane);
            if (rt.InFlightCount > 0)
                rt.InFlightCount--;

            if (rt.InFlightCount == 0 && rt.State == WorkerRunState.Draining)
            {
                rt.State = WorkerRunState.Stopped;
                rt.Note = null;
                rt.DrainWaiter?.TrySetResult();
                rt.DrainWaiter = null;
            }
        }
    }

    private async Task PersistDesiredStateAsync(WorkerLane lane, WorkerRunState state, CancellationToken cancellationToken)
    {
        if (_configStore is null)
            return;

        await _configStore.UpdateAsync(cfg =>
        {
            cfg.WorkerDesiredStates[lane] = state;
            return cfg;
        }, cancellationToken).ConfigureAwait(false);
    }

    private async Task ForEachLaneAsync(Func<WorkerLane, Task> action)
    {
        foreach (var lane in Enum.GetValues<WorkerLane>())
        {
            await action(lane).ConfigureAwait(false);
        }
    }

    private LaneRuntime GetRuntime(WorkerLane lane) =>
        _lanes.TryGetValue(lane, out var rt)
            ? rt
            : throw new ArgumentOutOfRangeException(nameof(lane), lane, "Unsupported worker lane.");

    private sealed class InFlightScope(WorkerOrchestrator owner, WorkerLane lane) : IDisposable
    {
        private int _disposed;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
                owner.ReleaseInFlight(lane);
        }
    }
}
