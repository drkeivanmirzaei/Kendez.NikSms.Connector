using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;

namespace NikSms.Connector.Core.Logging;

/// <summary>
/// Writes redacted logs to both the in-memory <see cref="ILiveLogStore"/> and daily rolling files under <c>logs/</c>.
/// </summary>
public sealed class ConnectorLoggerProvider : ILoggerProvider
{
    private readonly ILiveLogStore _liveStore;
    private readonly string _logDirectory;
    private readonly LogLevel _minimumLevel;
    private readonly Lock _fileLock = new();
    private readonly ConcurrentDictionary<string, ConnectorLogger> _loggers = new();

    private string _currentDateKey = string.Empty;
    private StreamWriter? _writer;
    private bool _disposed;

    public ConnectorLoggerProvider(
        ILiveLogStore liveStore,
        string logDirectory,
        LogLevel minimumLevel = LogLevel.Information)
    {
        _liveStore = liveStore ?? throw new ArgumentNullException(nameof(liveStore));
        ArgumentException.ThrowIfNullOrWhiteSpace(logDirectory);
        _logDirectory = logDirectory;
        _minimumLevel = minimumLevel;
        Directory.CreateDirectory(_logDirectory);
    }

    public ILogger CreateLogger(string categoryName) =>
        _loggers.GetOrAdd(categoryName, name => new ConnectorLogger(this, name));

    internal void Write(LogLevel level, string category, string message, Exception? exception)
    {
        if (_disposed || level == LogLevel.None || level < _minimumLevel)
            return;

        var exceptionText = exception?.ToString();
        _liveStore.Append(level, category, message, exceptionText);

        var safeMessage = SecretRedactor.Redact(message);
        var safeException = exceptionText is null ? null : SecretRedactor.Redact(exceptionText);

        var now = DateTimeOffset.UtcNow;
        var dateKey = now.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

        lock (_fileLock)
        {
            if (_disposed)
                return;

            EnsureWriter(dateKey);
            if (_writer is null)
                return;

            _writer.Write('[');
            _writer.Write(now.ToString("yyyy-MM-dd HH:mm:ss.fff 'UTC'", CultureInfo.InvariantCulture));
            _writer.Write("] [");
            _writer.Write(GetShortLevel(level));
            _writer.Write("] ");
            _writer.Write(category);
            _writer.Write(": ");
            _writer.WriteLine(safeMessage);

            if (!string.IsNullOrEmpty(safeException))
                _writer.WriteLine(safeException);

            _writer.Flush();
        }
    }

    private void EnsureWriter(string dateKey)
    {
        if (_writer is not null && string.Equals(_currentDateKey, dateKey, StringComparison.Ordinal))
            return;

        _writer?.Dispose();
        Directory.CreateDirectory(_logDirectory);

        var filePath = Path.Combine(_logDirectory, $"connector-{dateKey}.log");
        var stream = new FileStream(filePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        _writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        _currentDateKey = dateKey;
    }

    private static string GetShortLevel(LogLevel level) => level switch
    {
        LogLevel.Trace => "TRC",
        LogLevel.Debug => "DBG",
        LogLevel.Information => "INF",
        LogLevel.Warning => "WRN",
        LogLevel.Error => "ERR",
        LogLevel.Critical => "CRT",
        _ => "LOG"
    };

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        lock (_fileLock)
        {
            _writer?.Dispose();
            _writer = null;
        }
    }

    private sealed class ConnectorLogger(ConnectorLoggerProvider provider, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None && logLevel >= provider._minimumLevel;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
                return;

            var formatted = formatter(state, exception);
            if (string.IsNullOrEmpty(formatted) && exception is null)
                return;

            provider.Write(logLevel, category, formatted, exception);
        }
    }
}
