using NikSms.Connector.Core.Models;

namespace NikSms.Connector.Core.Configuration;

/// <summary>
/// Thread-safe persistence abstraction for local connector settings.
/// </summary>
public interface IConfigStore
{
    Task<ConnectorConfig> LoadAsync(CancellationToken cancellationToken = default);
    Task SaveAsync(ConnectorConfig config, CancellationToken cancellationToken = default);
    Task<ConnectorConfig> UpdateAsync(Func<ConnectorConfig, ConnectorConfig> updater, CancellationToken cancellationToken = default);
}
