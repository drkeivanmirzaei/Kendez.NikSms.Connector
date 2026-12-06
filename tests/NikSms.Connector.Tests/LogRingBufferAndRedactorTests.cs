using Microsoft.Extensions.Logging;
using NikSms.Connector.Core.Logging;

namespace NikSms.Connector.Tests;

public sealed class LogRingBufferAndRedactorTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "niksms-log-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void SecretRedactor_MasksApiKeysAndConnectionPasswords()
    {
        const string raw = """Calling {"ApiKey":"my-secret-guid-1234"} and Server=db;Password=SuperSecret!;Pwd=Abc;url=postgres://user:pgpass@10.0.0.5/db""";

        var redacted = SecretRedactor.Redact(raw);

        Assert.DoesNotContain("my-secret-guid-1234", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("SuperSecret!", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("Abc", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("pgpass", redacted, StringComparison.Ordinal);
        Assert.Contains("***REDACTED***", redacted, StringComparison.Ordinal);
    }

    [Fact]
    public void RingBuffer_CapsCapacityAndRedactsMessages()
    {
        var ring = new InMemoryLogRingBuffer(capacity: 5);

        for (var i = 1; i <= 8; i++)
        {
            ring.Append(LogLevel.Information, "Worker", $"msg-{i} ApiKey=secret-{i}");
        }

        var recent = ring.GetRecent(10);
        Assert.Equal(5, recent.Count);
        Assert.Equal(4, recent[0].Sequence);
        Assert.Equal(8, recent[^1].Sequence);
        Assert.DoesNotContain("secret-8", recent[^1].Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RingBuffer_StreamsLiveEntriesToSubscribers()
    {
        var ring = new InMemoryLogRingBuffer();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        var received = new List<LogEntry>();
        var readerTask = Task.Run(async () =>
        {
            await foreach (var item in ring.SubscribeAsync(cts.Token))
            {
                received.Add(item);
                if (received.Count == 2)
                    break;
            }
        }, cts.Token);

        await Task.Delay(50, cts.Token);
        ring.Append(LogLevel.Information, "Test", "first");
        ring.Append(LogLevel.Warning, "Test", "second");

        await readerTask;
        Assert.Equal(2, received.Count);
        Assert.Equal("first", received[0].Message);
        Assert.Equal("second", received[1].Message);
    }

    [Fact]
    public void ConnectorLoggerProvider_WritesRedactedRollingLogFile()
    {
        var ring = new InMemoryLogRingBuffer();
        var logsDir = Path.Combine(_tempDir, "logs");

        using (var provider = new ConnectorLoggerProvider(ring, logsDir, LogLevel.Information))
        {
            var logger = provider.CreateLogger("NikSms.Test");
            logger.LogInformation("Connecting with Password=HiddenDbPass;ApiKey=secret_999");
        }

        var files = Directory.GetFiles(logsDir, "connector-*.log");
        Assert.Single(files);
        var content = File.ReadAllText(files[0]);
        Assert.DoesNotContain("HiddenDbPass", content, StringComparison.Ordinal);
        Assert.DoesNotContain("secret_999", content, StringComparison.Ordinal);
        Assert.Contains("***REDACTED***", content, StringComparison.Ordinal);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }
}
