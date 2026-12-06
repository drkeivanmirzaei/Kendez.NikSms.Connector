namespace NikSms.Connector.NikSmsClient.Models;

/// <summary>
/// Matches <c>Kendez.NikSms.WebService.Abstraction.Types.WebserviceBlockType</c>.
/// </summary>
public enum NikSmsBlockType
{
    None = 0,
    ApiStatus = 1,
    PanelStatus = 2,
    CreditBlocked = 3,
    FilterBlocked = 4,
    IpBlocked = 5,
    CountryBlocked = 6,
    ApiKeyNotExist = 7,
    PanelExpired = 8,
    AuthenticateError = 9,
    ServiceTypeBlock = 10,
    ApiTypeBlock = 11,
    DebugMode = 12,
    SenderNumberFaultSet = 13,
    RateLimitExceeded = 14
}

/// <summary>
/// Matches <c>Kendez.NikSms.WebService.Abstraction.Types.MessageStatus</c>.
/// </summary>
public enum NikSmsMessageStatus : byte
{
    Successful = 1,
    UnknownError = 2,
    InsufficientCredit = 3,
    ForbiddenHours = 4,
    Filtered = 5,
    NoFilters = 6,
    PrivateNumberIsDisable = 7,
    ArgumentIsNullOrIncorrect = 8,
    MessageBodyIsNullOrEmpty = 9,
    PrivateNumberIsIncorrect = 10,
    ReceptionNumberIsIncorrect = 11,
    SentTypeIsIncorrect = 12,
    Warning = 13,
    PanelIsBlocked = 14,
    SiteUpdating = 15,
    AudioMessageNotAllowed = 16,
    AudioMessageFileSizeNotAllowed = 17,
    PanelExpired = 18,
    InvalidUserNameOrPass = 19,
    UserIsWaitForApprove = 20,
    UserApiBlocked = 21,
    CheckedByAi = 22,
    HavePendingFilter = 23,
    FailedToCheck = 24
}

public enum NikSmsRateCategory
{
    Single = 1,
    Otp = 2,
    Group = 3,
    Ptp = 4,
    Inquiry = 5
}

public enum NikSmsOutcomeKind
{
    Success = 1,
    RateLimited = 2,
    AccountBlocked = 3,
    MessageRejected = 4,
    PendingFilter = 5,
    TransientError = 6
}
