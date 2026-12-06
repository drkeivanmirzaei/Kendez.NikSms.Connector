using Microsoft.Extensions.Logging;

namespace NikSms.Connector.Core.Logging;

public sealed record LogEntry(
    long Sequence,
    DateTimeOffset TimestampUtc,
    LogLevel Level,
    string Category,
    string Message,
    string? Exception = null);
