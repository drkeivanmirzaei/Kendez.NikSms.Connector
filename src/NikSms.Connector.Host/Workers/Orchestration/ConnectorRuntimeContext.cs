using NikSms.Connector.Core.Configuration;
using NikSms.Connector.Core.Models;
using NikSms.Connector.Core.Security;
using NikSms.Connector.Data.Abstractions;
using NikSms.Connector.Data.Repositories;
using NikSms.Connector.NikSmsClient.RateLimiting;

namespace NikSms.Connector.Host.Workers.Orchestration;

public sealed record RuntimeContextSnapshot(
    ConnectorConfig Config,
    string ApiKey,
    IOutboxRepository Repository);

/// <summary>
/// Resolves decrypted runtime settings and the active <see cref="IOutboxRepository"/>,
/// automatically refreshing rate limits whenever configuration changes.
/// </summary>
public sealed class ConnectorRuntimeContext(
    IConfigStore configStore,
    ISecretProtector secretProtector,
    IOutboxRepositoryFactory repositoryFactory,
    IAdaptiveRateLimiter rateLimiter) : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private RuntimeContextSnapshot? _cached;

    public async Task<RuntimeContextSnapshot?> TryGetSnapshotAsync(CancellationToken cancellationToken = default)
    {
        var cached = _cached;
        if (cached is not null)
            return cached;

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_cached is not null)
                return _cached;

            var config = await configStore.LoadAsync(cancellationToken).ConfigureAwait(false);
            if (!config.IsSetupCompleted
                || string.IsNullOrWhiteSpace(config.NikSms.EncryptedApiKey)
                || string.IsNullOrWhiteSpace(config.Database.EncryptedConnectionString))
            {
                return null;
            }

            var apiKey = secretProtector.Unprotect(config.NikSms.EncryptedApiKey);
            var connString = secretProtector.Unprotect(config.Database.EncryptedConnectionString);
            if (string.IsNullOrWhiteSpace(apiKey) || string.IsNullOrWhiteSpace(connString))
                return null;

            rateLimiter.UpdateLimits(config.Workers);
            var repo = repositoryFactory.CreateFromConfig(config, connString);

            _cached = new RuntimeContextSnapshot(config, apiKey, repo);
            return _cached;
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Invalidate() => _cached = null;

    public void Dispose() => _gate.Dispose();
}
