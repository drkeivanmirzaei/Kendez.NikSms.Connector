namespace NikSms.Connector.Core.Enums;

/// <summary>
/// Execution state of an individual connector worker lane.
/// </summary>
public enum WorkerRunState
{
    Stopped = 0,
    Running = 1,
    Paused = 2,
    Draining = 3,
    AutoPaused = 4
}
