using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;

namespace NikSms.Connector.Core.Logging;

/// <summary>
/// Thread-safe circular buffer holding the latest log entries and fanning them out to live subscribers.
/// </summary>
public sealed class InMemoryLogRingBuffer : ILiveLogStore
{
    public const int DefaultCapacity = 2_000;

    private readonly int _capacity;
    private readonly LogEntry?[] _buffer;
    private readonly Lock _lock = new();
    private readonly Dictionary<Guid, Channel<LogEntry>> _subscribers = [];

    private long _nextSequence;
    private int _writeIndex;
    private int _count;

    public InMemoryLogRingBuffer(int capacity = DefaultCapacity)
    {
        if (capacity <= 0)
            throw new ArgumentOutOfRangeException(nameof(capacity));

        _capacity = capacity;
        _buffer = new LogEntry?[capacity];
    }

    public void Append(LogLevel level, string category, string message, string? exception = null)
    {
        var safeMessage = SecretRedactor.Redact(message);
        var safeException = exception is null ? null : SecretRedactor.Redact(exception);

        LogEntry entry;
        Channel<LogEntry>[] activeSubscribers;

        lock (_lock)
        {
            var seq = ++_nextSequence;
            entry = new LogEntry(seq, DateTimeOffset.UtcNow, level, category, safeMessage, safeException);

            _buffer[_writeIndex] = entry;
            _writeIndex = (_writeIndex + 1) % _capacity;
            if (_count < _capacity)
                _count++;

            activeSubscribers = _subscribers.Count > 0
                ? [.. _subscribers.Values]
                : [];
        }

        foreach (var channel in activeSubscribers)
        {
            channel.Writer.TryWrite(entry);
        }
    }

    public IReadOnlyList<LogEntry> GetRecent(int maxCount = 200, LogLevel minLevel = LogLevel.Trace)
    {
        if (maxCount <= 0)
            return [];

        lock (_lock)
        {
            if (_count == 0)
                return [];

            var result = new List<LogEntry>(Math.Min(maxCount, _count));
            var start = (_writeIndex - _count + _capacity) % _capacity;

            for (var i = 0; i < _count; i++)
            {
                var idx = (start + i) % _capacity;
                var entry = _buffer[idx];
                if (entry is not null && entry.Level >= minLevel)
                    result.Add(entry);
            }

            if (result.Count <= maxCount)
                return result;

            return result.GetRange(result.Count - maxCount, maxCount);
        }
    }

    public async IAsyncEnumerable<LogEntry> SubscribeAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var subscriberId = Guid.NewGuid();
        var channel = Channel.CreateBounded<LogEntry>(new BoundedChannelOptions(256)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false
        });

        lock (_lock)
        {
            _subscribers[subscriberId] = channel;
        }

        try
        {
            await foreach (var item in channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                yield return item;
            }
        }
        finally
        {
            lock (_lock)
            {
                _subscribers.Remove(subscriberId);
            }
            channel.Writer.TryComplete();
        }
    }
}
