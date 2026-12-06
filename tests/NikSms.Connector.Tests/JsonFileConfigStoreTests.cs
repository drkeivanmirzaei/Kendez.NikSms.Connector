using NikSms.Connector.Core.Configuration;
using NikSms.Connector.Core.Enums;
using NikSms.Connector.Core.Models;

namespace NikSms.Connector.Tests;

public sealed class JsonFileConfigStoreTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "niksms-cfg-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task LoadAsync_ReturnsDefaultConfigWhenFileMissing()
    {
        using var store = new JsonFileConfigStore(_tempDir);

        var config = await store.LoadAsync();

        Assert.False(config.IsSetupCompleted);
        Assert.Equal("fa", config.UiLanguage);
        Assert.Equal("https://webservice.niksms.com", config.NikSms.ApiBaseUrl);
        Assert.Equal(90, config.Workers.GroupBatchSize);
        Assert.Equal(20, config.Workers.PtpBatchSize);
        Assert.Equal(100, config.Workers.StatusBatchSize);
    }

    [Fact]
    public async Task SaveAndReload_PreservesAllSettingsAtomically()
    {
        using var store = new JsonFileConfigStore(_tempDir);

        var saved = await store.UpdateAsync(cfg =>
        {
            cfg.IsSetupCompleted = true;
            cfg.UiLanguage = "en";
            cfg.Database.Engine = DatabaseEngine.Oracle;
            cfg.Database.TableName = "NIKSMS_OUTBOX";
            cfg.WorkerDesiredStates[WorkerLane.Bulk] = WorkerRunState.Paused;
            return cfg;
        });

        Assert.True(saved.IsSetupCompleted);

        var reloaded = await store.LoadAsync();
        Assert.True(reloaded.IsSetupCompleted);
        Assert.Equal("en", reloaded.UiLanguage);
        Assert.Equal(DatabaseEngine.Oracle, reloaded.Database.Engine);
        Assert.Equal("NIKSMS_OUTBOX", reloaded.Database.TableName);
        Assert.Equal(WorkerRunState.Paused, reloaded.WorkerDesiredStates[WorkerLane.Bulk]);
        Assert.Empty(Directory.GetFiles(_tempDir, "*.tmp"));
    }

    [Fact]
    public async Task ConcurrentUpdates_PreserveConsistency()
    {
        using var store = new JsonFileConfigStore(_tempDir);

        var tasks = Enumerable.Range(0, 12).Select(i =>
            store.UpdateAsync(cfg =>
            {
                cfg.Workers.LeaseSeconds = 60 + i;
                return cfg;
            }));

        await Task.WhenAll(tasks);

        var finalCfg = await store.LoadAsync();
        Assert.InRange(finalCfg.Workers.LeaseSeconds, 60, 71);
        Assert.Empty(Directory.GetFiles(_tempDir, "*.tmp"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }
}
