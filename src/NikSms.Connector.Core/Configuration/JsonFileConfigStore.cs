using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using NikSms.Connector.Core.Models;

namespace NikSms.Connector.Core.Configuration;

/// <summary>
/// Persists <see cref="ConnectorConfig"/> in <c>config.json</c> using atomic temp-file swap.
/// </summary>
public sealed class JsonFileConfigStore : IConfigStore, IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _configPath;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public JsonFileConfigStore(string dataDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        Directory.CreateDirectory(dataDirectory);
        _configPath = Path.Combine(dataDirectory, "config.json");
    }

    public async Task<ConnectorConfig> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await ReadInternalAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(ConnectorConfig config, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await WriteInternalAsync(config, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<ConnectorConfig> UpdateAsync(Func<ConnectorConfig, ConnectorConfig> updater, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(updater);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var current = await ReadInternalAsync(cancellationToken).ConfigureAwait(false);
            var updated = updater(current) ?? throw new InvalidOperationException("Config updater returned null.");
            await WriteInternalAsync(updated, cancellationToken).ConfigureAwait(false);
            return updated;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<ConnectorConfig> ReadInternalAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_configPath))
            return new ConnectorConfig();

        var json = await File.ReadAllTextAsync(_configPath, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(json))
            return new ConnectorConfig();

        return JsonSerializer.Deserialize<ConnectorConfig>(json, JsonOptions) ?? new ConnectorConfig();
    }

    private async Task WriteInternalAsync(ConnectorConfig config, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(_configPath)!;
        Directory.CreateDirectory(directory);

        var tempPath = Path.Combine(directory, $"config.{Guid.NewGuid():N}.tmp");
        var json = JsonSerializer.Serialize(config, JsonOptions);

        await File.WriteAllTextAsync(tempPath, json, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(tempPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        File.Move(tempPath, _configPath, overwrite: true);
    }

    public void Dispose() => _gate.Dispose();
}
