namespace NikSms.Connector.Core.Enums;

/// <summary>
/// Processing lifecycle state of a row in the customer outbox table.
/// </summary>
public enum OutboxState : short
{
    Pending = 0,
    Processing = 1,
    Sent = 2,
    Delivered = 3,
    Undelivered = 4,
    Failed = 5,
    Canceled = 6
}
