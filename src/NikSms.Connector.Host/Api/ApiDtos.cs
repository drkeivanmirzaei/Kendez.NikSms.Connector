using NikSms.Connector.Core.Enums;
using NikSms.Connector.Core.Models;
using NikSms.Connector.Data.Models;
using NikSms.Connector.Host.Workers.Orchestration;
using NikSms.Connector.NikSmsClient.Models;
using NikSms.Connector.NikSmsClient.RateLimiting;
using NikSms.Connector.NikSmsClient.Resilience;

namespace NikSms.Connector.Host.Api;

public sealed record AuthStatusResponse(
    bool IsAuthenticated,
    bool HasAdminPassword,
    bool IsSetupCompleted,
    string UiLanguage);

public sealed record LoginRequest(string Password);

public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

public sealed record InitAdminRequest(string Password, string UiLanguage = "fa", string? AdminUsername = null);

public sealed record RecoveryRequestCodeRequest(string Method);

public sealed record RecoveryConfirmRequest(string Method, string Code, string NewPassword);

public sealed record UpdateCheckResponse(
    string CurrentVersion,
    string? LatestVersion,
    bool UpdateAvailable,
    bool CanAutoUpdate,
    string RuntimeMode,
    string? RuntimeIdentifier,
    string? ReleaseNotesUrl,
    string? ErrorMessage);

public sealed record UpdateApplyResponse(
    bool Started,
    string TargetVersion,
    string Message);

public sealed record TestNikSmsRequest(string? ApiBaseUrl, string? ApiKey);

public sealed record TestNikSmsResponse(
    bool Success,
    decimal? CreditBalance,
    int? Currency,
    DateTime? ExpiresAt,
    string? ErrorCode,
    string? ErrorMessage);

public sealed record DbTargetRequest(
    DatabaseEngine Engine,
    string? ConnectionString,
    string? SchemaName,
    string TableName = "niksms_outbox",
    string AgentUsername = "niksms_agent");

public sealed record TestDbResponse(
    DbConnectionTestResult Connection,
    PermissionCheckResult? Permissions);

public sealed record CompleteSetupRequest(
    string UiLanguage,
    string? ApiBaseUrl,
    string? ApiKey,
    string? DefaultSenderNumber,
    bool OmitSenderNumberWhenEmpty,
    DatabaseEngine Engine,
    string? ConnectionString,
    string? SchemaName,
    string TableName = "niksms_outbox",
    WorkerSettings? Workers = null);

public sealed record WorkerControlRequest(WorkerLane? Lane = null);

public sealed record DashboardResponse(
    bool IsSetupCompleted,
    string UiLanguage,
    DatabaseEngine Engine,
    string QualifiedTable,
    CircuitBreakerState CircuitBreaker,
    IReadOnlyList<WorkerLaneSnapshot> Lanes,
    IReadOnlyDictionary<NikSmsRateCategory, RateCategorySnapshot> RateLimits,
    RuntimeMetricsSnapshot Metrics,
    OutboxQueueStats? QueueStats);

public sealed record MessageIdsRequest(IReadOnlyList<long>? Ids);

public sealed record TestSmsRequest(
    string RecipientPhone,
    string MessageText,
    string? SenderNumber,
    bool IsOtp,
    string Mode = "outbox");

public sealed record TestSmsResponse(
    bool Accepted,
    string Mode,
    long? OutboxId,
    string? OperationId,
    string? MessageId,
    string? ErrorMessage);

public sealed record RedactedSettingsResponse(
    bool IsSetupCompleted,
    string UiLanguage,
    string AdminUsername,
    string ApiBaseUrl,
    bool HasApiKey,
    string MaskedApiKey,
    string DefaultSenderNumber,
    bool OmitSenderNumberWhenEmpty,
    DatabaseEngine Engine,
    bool HasConnectionString,
    string SchemaName,
    string TableName,
    WorkerSettings Workers);

public sealed record UpdateSettingsRequest(
    string? UiLanguage,
    string? AdminUsername,
    string? ApiBaseUrl,
    string? ApiKey,
    string? DefaultSenderNumber,
    bool? OmitSenderNumberWhenEmpty,
    DatabaseEngine? Engine,
    string? ConnectionString,
    string? SchemaName,
    string? TableName,
    WorkerSettings? Workers);
