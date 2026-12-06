namespace NikSms.Connector.Host.Workers.Orchestration;

public sealed record RuntimeMetricsSnapshot(
    long TotalSmsSent,
    long TotalDelivered,
    long TotalFailed,
    long TotalApiRequests,
    int SmsSentLastMinute,
    int ApiRequestsLastMinute,
    decimal? LastKnownCredit,
    DateTime? LastKnownExpireDateUtc,
    DateTimeOffset? LastPanelCheckUtc);

/// <summary>
/// Thread-safe in-memory telemetry tracker backing the real-time dashboard.
/// </summary>
public sealed class RuntimeMetricsTracker(TimeProvider? timeProvider = null)
{
    private sealed record TimedCount(long TimestampMs, int Count);

    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private readonly Lock _lock = new();
    private readonly Queue<TimedCount> _smsWindow = new();
    private readonly Queue<TimedCount> _apiWindow = new();

    private long _totalSmsSent;
    private long _totalDelivered;
    private long _totalFailed;
    private long _totalApiRequests;
    private decimal? _lastKnownCredit;
    private DateTime? _lastKnownExpireDateUtc;
    private DateTimeOffset? _lastPanelCheckUtc;

    public void RecordSmsSent(int count)
    {
        if (count <= 0)
            return;

        var nowMs = _timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
        lock (_lock)
        {
            _totalSmsSent += count;
            _smsWindow.Enqueue(new TimedCount(nowMs, count));
            PruneOld(_smsWindow, nowMs);
        }
    }

    public void RecordApiRequest()
    {
        var nowMs = _timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
        lock (_lock)
        {
            _totalApiRequests++;
            _apiWindow.Enqueue(new TimedCount(nowMs, 1));
            PruneOld(_apiWindow, nowMs);
        }
    }

    public void RecordDelivered(int count)
    {
        if (count > 0)
            Interlocked.Add(ref _totalDelivered, count);
    }

    public void RecordFailed(int count)
    {
        if (count > 0)
            Interlocked.Add(ref _totalFailed, count);
    }

    public void UpdatePanelInfo(decimal? credit, DateTime? expireDateUtc)
    {
        lock (_lock)
        {
            if (credit.HasValue)
                _lastKnownCredit = credit.Value;
            if (expireDateUtc.HasValue)
                _lastKnownExpireDateUtc = expireDateUtc.Value;
            _lastPanelCheckUtc = _timeProvider.GetUtcNow();
        }
    }

    public RuntimeMetricsSnapshot GetSnapshot()
    {
        var nowMs = _timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
        lock (_lock)
        {
            PruneOld(_smsWindow, nowMs);
            PruneOld(_apiWindow, nowMs);

            return new RuntimeMetricsSnapshot(
                _totalSmsSent,
                Interlocked.Read(ref _totalDelivered),
                Interlocked.Read(ref _totalFailed),
                _totalApiRequests,
                _smsWindow.Sum(x => x.Count),
                _apiWindow.Sum(x => x.Count),
                _lastKnownCredit,
                _lastKnownExpireDateUtc,
                _lastPanelCheckUtc);
        }
    }

    private static void PruneOld(Queue<TimedCount> queue, long nowMs)
    {
        var cutoff = nowMs - 60_000;
        while (queue.Count > 0 && queue.Peek().TimestampMs < cutoff)
            queue.Dequeue();
    }
}
