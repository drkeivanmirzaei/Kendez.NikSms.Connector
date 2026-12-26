using System.Text.Json.Serialization;

namespace NikSms.Connector.NikSmsClient.Models;

public static class NikSmsApiDefaults
{
    public const string ServiceType = "NiksmsConnector";
}

public sealed record SingleSendRequest
{
    public string ApiKey { get; init; } = string.Empty;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SenderNumber { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? SendDate { get; init; }

    public string Phone { get; init; } = string.Empty;
    public string? MessageId { get; init; }
    public string Message { get; init; } = string.Empty;
    public byte SendType { get; init; } = 1;
    public string ServiceType { get; init; } = NikSmsApiDefaults.ServiceType;
}

public sealed record GroupRecipientItem
{
    public string Phone { get; init; } = string.Empty;
    public string? MessageId { get; init; }
}

public sealed record GroupSendRequest
{
    public string ApiKey { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SenderNumber { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? SendDate { get; init; }

    public IReadOnlyList<GroupRecipientItem> Recipients { get; init; } = [];
    public byte SendType { get; init; } = 1;
    public string ServiceType { get; init; } = NikSmsApiDefaults.ServiceType;
}

public sealed record PtpRecipientItem
{
    public string Message { get; init; } = string.Empty;
    public string Phone { get; init; } = string.Empty;
    public string? MessageId { get; init; }
}

public sealed record PtpSendRequest
{
    public string ApiKey { get; init; } = string.Empty;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SenderNumber { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? SendDate { get; init; }

    public IReadOnlyList<PtpRecipientItem> Recipients { get; init; } = [];
    public byte SendType { get; init; } = 1;
    public string ServiceType { get; init; } = NikSmsApiDefaults.ServiceType;
}

public sealed record SmsStatusBatchRequest
{
    public string ApiKey { get; init; } = string.Empty;
    public IReadOnlyList<string> MessageIds { get; init; } = [];
    public string ServiceType { get; init; } = NikSmsApiDefaults.ServiceType;
}

public sealed record NikSmsSendResult(
    NikSmsMessageStatus Status,
    string Message,
    string OperationId,
    IReadOnlyList<string> MessageIds);

public sealed record NikSmsStatusItem(
    string MessageId,
    byte Status);

public sealed record NikSmsCreditInfo(
    decimal Balance,
    int Currency);

public sealed record NikSmsExpireDateInfo(
    DateTime ExpiresAt);

public sealed record NikSmsApiResult<T>
{
    public NikSmsOutcomeKind Outcome { get; init; }
    public int HttpStatusCode { get; init; }
    public T? Data { get; init; }
    public NikSmsBlockType BlockType { get; init; } = NikSmsBlockType.None;
    public NikSmsMessageStatus? MessageStatus { get; init; }
    public string? ErrorCode { get; init; }
    public string? ErrorMessage { get; init; }
    public int? RateLimitLimit { get; init; }
    public int? RetryAfterSeconds { get; init; }

    public bool IsSuccess => Outcome == NikSmsOutcomeKind.Success;
}
