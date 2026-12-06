using NikSms.Connector.Core.Enums;

namespace NikSms.Connector.Core.Models;

/// <summary>
/// Represents a single SMS row in the customer's outbox database table.
/// </summary>
public sealed class OutboxMessage
{
    public long Id { get; set; }
    public string RecipientPhone { get; set; } = string.Empty;
    public string MessageText { get; set; } = string.Empty;
    public string? SenderNumber { get; set; }
    public bool IsOtp { get; set; }
    public short Priority { get; set; }
    public DateTime? ScheduledAt { get; set; }
    public string? ClientRefId { get; set; }
    public DateTime CreatedAt { get; set; }

    public OutboxState State { get; set; } = OutboxState.Pending;
    public string? NikSmsMessageId { get; set; }
    public string? NikSmsOperationId { get; set; }
    public short? DeliveryStatusCode { get; set; }
    public string? DeliveryStatusText { get; set; }

    public int RetryCount { get; set; }
    public DateTime? NextRetryAt { get; set; }
    public DateTime? NextDeliveryCheckAt { get; set; }
    public DateTime? LockedUntil { get; set; }
    public string? WorkerId { get; set; }

    public DateTime? SentAt { get; set; }
    public DateTime? DeliveredAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public string? ErrorCode { get; set; }
    public string? ErrorMessage { get; set; }
}
