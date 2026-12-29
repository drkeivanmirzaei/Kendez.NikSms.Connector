using NikSms.Connector.Core.Enums;

namespace NikSms.Connector.Core.Models;

/// <summary>
/// Local connector configuration persisted in encrypted JSON storage outside the customer database.
/// </summary>
public sealed class ConnectorConfig
{
    public bool IsSetupCompleted { get; set; }
    public string UiLanguage { get; set; } = "fa";
    public string AdminUsername { get; set; } = string.Empty;
    public string AdminPasswordHash { get; set; } = string.Empty;
    public NikSmsSettings NikSms { get; set; } = new();
    public DatabaseSettings Database { get; set; } = new();
    public WorkerSettings Workers { get; set; } = new();

    public Dictionary<WorkerLane, WorkerRunState> WorkerDesiredStates { get; set; } = new()
    {
        [WorkerLane.Otp] = WorkerRunState.Running,
        [WorkerLane.Bulk] = WorkerRunState.Running,
        [WorkerLane.Delivery] = WorkerRunState.Running,
        [WorkerLane.Recovery] = WorkerRunState.Running
    };
}

public sealed class NikSmsSettings
{
    public string ApiBaseUrl { get; set; } = "https://webservice.niksms.com";
    public string EncryptedApiKey { get; set; } = string.Empty;
    public string DefaultSenderNumber { get; set; } = string.Empty;
    public bool OmitSenderNumberWhenEmpty { get; set; } = true;
}

public sealed class DatabaseSettings
{
    public DatabaseEngine Engine { get; set; } = DatabaseEngine.SqlServer;
    public string EncryptedConnectionString { get; set; } = string.Empty;
    public string SchemaName { get; set; } = string.Empty;
    public string TableName { get; set; } = "niksms_outbox";
}

public sealed class WorkerSettings
{
    public int GroupBatchSize { get; set; } = 90;
    public int PtpBatchSize { get; set; } = 20;
    public int StatusBatchSize { get; set; } = 100;

    public int SingleRps { get; set; } = 31;
    public int OtpRps { get; set; } = 31;
    public int GroupRps { get; set; } = 22;
    public int PtpRps { get; set; } = 13;
    public int InquiryRps { get; set; } = 72;

    public int LeaseSeconds { get; set; } = 60;
    public int DeliveryInitialDelaySeconds { get; set; } = 20;
    public int DeliveryMaxTtlHours { get; set; } = 48;
}
