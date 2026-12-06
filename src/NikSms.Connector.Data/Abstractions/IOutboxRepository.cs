using NikSms.Connector.Core.Models;
using NikSms.Connector.Data.Models;

namespace NikSms.Connector.Data.Abstractions;

/// <summary>
/// Engine-agnostic repository contract for claiming, updating, and inspecting customer outbox rows.
/// </summary>
public interface IOutboxRepository
{
    Task<DbConnectionTestResult> TestConnectionAsync(CancellationToken cancellationToken = default);
    Task<PermissionCheckResult> VerifyTablePermissionsAsync(CancellationToken cancellationToken = default);
    Task EnsureTableCreatedAsync(CancellationToken cancellationToken = default);
    DbaScriptBundle GenerateDbaScripts(string agentUsername = "niksms_agent");
    SqlTransparencySnapshot GetSqlTransparency();

    Task<IReadOnlyList<OutboxMessage>> ClaimPendingAsync(
        bool isOtp,
        int batchSize,
        string workerId,
        int leaseSeconds,
        DateTime nowUtc,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<OutboxMessage>> ClaimExpiredProcessingAsync(
        int batchSize,
        string workerId,
        int leaseSeconds,
        DateTime nowUtc,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<OutboxMessage>> GetDueForDeliveryCheckAsync(
        int batchSize,
        DateTime nowUtc,
        CancellationToken cancellationToken = default);

    Task MarkSentAsync(IEnumerable<OutboxSentUpdate> updates, DateTime nowUtc, CancellationToken cancellationToken = default);
    Task MarkRetryAsync(IEnumerable<OutboxRetryUpdate> updates, DateTime nowUtc, CancellationToken cancellationToken = default);
    Task MarkFailedAsync(IEnumerable<OutboxFailedUpdate> updates, DateTime nowUtc, CancellationToken cancellationToken = default);
    Task MarkDeliveryUpdatesAsync(IEnumerable<OutboxDeliveryUpdate> updates, DateTime nowUtc, CancellationToken cancellationToken = default);

    Task<OutboxQueueStats> GetQueueStatsAsync(CancellationToken cancellationToken = default);
    Task<OutboxPageResult> QueryMessagesAsync(OutboxQueryFilter filter, CancellationToken cancellationToken = default);
    Task<int> RetryFailedAsync(IReadOnlyList<long>? ids, DateTime nowUtc, CancellationToken cancellationToken = default);
    Task<int> CancelPendingAsync(IReadOnlyList<long>? ids, DateTime nowUtc, CancellationToken cancellationToken = default);
    Task<long> InsertTestMessageAsync(
        string recipientPhone,
        string messageText,
        string? senderNumber,
        bool isOtp,
        string? clientRefId,
        DateTime nowUtc,
        CancellationToken cancellationToken = default);
}
