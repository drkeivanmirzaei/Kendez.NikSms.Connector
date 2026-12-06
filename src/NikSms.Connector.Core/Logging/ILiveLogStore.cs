using Microsoft.Extensions.Logging;

namespace NikSms.Connector.Core.Logging;

/// <summary>
/// Bounded live log store backing both the real-time web UI stream (SSE) and recent-log diagnostics.
/// </summary>
public interface ILiveLogStore
{
    void Append(LogLevel level, string category, string message, string? exception = null);
    IReadOnlyList<LogEntry> GetRecent(int maxCount = 200, LogLevel minLevel = LogLevel.Trace);
    IAsyncEnumerable<LogEntry> SubscribeAsync(CancellationToken cancellationToken = default);
}
