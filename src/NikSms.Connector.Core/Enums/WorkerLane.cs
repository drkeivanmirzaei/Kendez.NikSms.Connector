namespace NikSms.Connector.Core.Enums;

/// <summary>
/// Independent background processing lanes managed by the connector.
/// </summary>
public enum WorkerLane
{
    Otp = 1,
    Bulk = 2,
    Delivery = 3,
    Recovery = 4
}
