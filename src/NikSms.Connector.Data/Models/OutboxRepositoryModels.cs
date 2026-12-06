using NikSms.Connector.Core.Enums;
using NikSms.Connector.Core.Models;

namespace NikSms.Connector.Data.Models;

public sealed record DbConnectionTestResult(
    bool Success,
    long LatencyMs,
    string? ServerVersion,
    string? ErrorMessage);

public sealed record PermissionCheckResult(
    bool TableExists,
    bool CanSelect,
    bool CanUpdate,
    string? ErrorMessage)
{
    public bool IsReadyForRuntime => TableExists && CanSelect && CanUpdate;
}

public sealed record DbaScriptBundle(
    DatabaseEngine Engine,
    string QualifiedTable,
    string CreateTableSql,
    string LeastPrivilegeGrantSql);

public sealed record SqlTransparencySnapshot(
    DatabaseEngine Engine,
    string QualifiedTable,
    IReadOnlyDictionary<string, string> Queries);

public sealed record OutboxSentUpdate(
    long Id,
    string NikSmsMessageId,
    string? NikSmsOperationId,
    DateTime SentAtUtc,
    DateTime NextDeliveryCheckAtUtc);

public sealed record OutboxRetryUpdate(
    long Id,
    int RetryCount,
    DateTime NextRetryAtUtc,
    string? ErrorCode,
    string ErrorMessage);

public sealed record OutboxFailedUpdate(
    long Id,
    string? ErrorCode,
    string ErrorMessage);

public sealed record OutboxDeliveryUpdate(
    long Id,
    OutboxState NewState,
    short? DeliveryStatusCode,
    string? DeliveryStatusText,
    DateTime? NextDeliveryCheckAtUtc,
    DateTime? DeliveredAtUtc);

public sealed record OutboxQueueStats(
    long PendingOtp,
    long PendingBulk,
    long Processing,
    long Sent,
    long Delivered,
    long Undelivered,
    long Failed,
    long Canceled)
{
    public long TotalPending => PendingOtp + PendingBulk;
}

public sealed record OutboxQueryFilter(
    OutboxState? State = null,
    bool? IsOtp = null,
    string? Search = null,
    DateTime? FromUtc = null,
    DateTime? ToUtc = null,
    int Page = 1,
    int PageSize = 50);

public sealed record OutboxPageResult(
    IReadOnlyList<OutboxMessage> Items,
    long TotalCount,
    int Page,
    int PageSize);
