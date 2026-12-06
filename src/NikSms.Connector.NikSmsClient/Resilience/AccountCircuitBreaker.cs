using NikSms.Connector.NikSmsClient.Models;

namespace NikSms.Connector.NikSmsClient.Resilience;

public enum CircuitBreakerTripKind
{
    None = 0,
    InsufficientCredit = 1,
    PanelExpired = 2,
    SenderNumberConfig = 3,
    PanelOrApiBlocked = 4,
    Authentication = 5,
    FilterBlocked = 6
}

public sealed record CircuitBreakerState(
    bool IsOpen,
    CircuitBreakerTripKind Kind,
    string ReasonCode,
    string ReasonFa,
    string ReasonEn,
    bool CanAutoRecoverByCreditCheck,
    bool CanAutoRecoverByExpiryCheck,
    DateTimeOffset? TrippedAtUtc);

/// <summary>
/// Halts outbound send lanes on account-wide NikSms blockers (credit/expiry/panel block/sender config mismatch)
/// and supports automatic recovery checks when credit or expiration is resolved.
/// </summary>
public sealed class AccountCircuitBreaker
{
    private readonly Lock _lock = new();
    private readonly TimeProvider _timeProvider;

    private CircuitBreakerState _state = ClosedState;

    private static readonly CircuitBreakerState ClosedState = new(
        false,
        CircuitBreakerTripKind.None,
        string.Empty,
        string.Empty,
        string.Empty,
        false,
        false,
        null);

    public AccountCircuitBreaker(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public CircuitBreakerState GetState()
    {
        lock (_lock)
        {
            return _state;
        }
    }

    public bool TryTripFromResult<T>(NikSmsApiResult<T> result)
    {
        ArgumentNullException.ThrowIfNull(result);

        if (result.IsSuccess || result.Outcome == NikSmsOutcomeKind.RateLimited)
            return false;

        if (TryClassifyBlockType(result.BlockType, out var blockTrip))
        {
            Trip(blockTrip.Kind, blockTrip.Code, blockTrip.Fa, blockTrip.En, blockTrip.AutoCredit, blockTrip.AutoExpiry);
            return true;
        }

        if (result.MessageStatus.HasValue && TryClassifyMessageStatus(result.MessageStatus.Value, out var statusTrip))
        {
            Trip(statusTrip.Kind, statusTrip.Code, statusTrip.Fa, statusTrip.En, statusTrip.AutoCredit, statusTrip.AutoExpiry);
            return true;
        }

        return false;
    }

    public void Trip(
        CircuitBreakerTripKind kind,
        string reasonCode,
        string reasonFa,
        string reasonEn,
        bool canAutoRecoverByCreditCheck = false,
        bool canAutoRecoverByExpiryCheck = false)
    {
        lock (_lock)
        {
            _state = new CircuitBreakerState(
                true,
                kind,
                reasonCode,
                reasonFa,
                reasonEn,
                canAutoRecoverByCreditCheck,
                canAutoRecoverByExpiryCheck,
                _timeProvider.GetUtcNow());
        }
    }

    public void Reset()
    {
        lock (_lock)
        {
            _state = ClosedState;
        }
    }

    private sealed record TripDescriptor(
        CircuitBreakerTripKind Kind,
        string Code,
        string Fa,
        string En,
        bool AutoCredit,
        bool AutoExpiry);

    private static bool TryClassifyBlockType(NikSmsBlockType blockType, out TripDescriptor descriptor)
    {
        descriptor = blockType switch
        {
            NikSmsBlockType.CreditBlocked => new(
                CircuitBreakerTripKind.InsufficientCredit,
                "CREDIT_BLOCKED",
                "اعتبار پنل کافی نیست. ارسال به‌صورت خودکار متوقف شد و پس از شارژ پنل ادامه می‌یابد.",
                "Insufficient panel credit. Sending is auto-paused and will resume automatically after recharge.",
                true,
                false),
            NikSmsBlockType.PanelExpired => new(
                CircuitBreakerTripKind.PanelExpired,
                "PANEL_EXPIRED",
                "اعتبار زمانی پنل به پایان رسیده است.",
                "Your NikSms panel subscription has expired.",
                false,
                true),
            NikSmsBlockType.SenderNumberFaultSet => new(
                CircuitBreakerTripKind.SenderNumberConfig,
                "SENDER_NUMBER_MISMATCH",
                "ناسازگاری تنظیم خط ارسال پیش‌فرض بین پنل و کانکتور (ارسال یا حذف SenderNumber را بررسی کنید).",
                "SenderNumber mismatch with your panel default sender configuration.",
                false,
                false),
            NikSmsBlockType.FilterBlocked => new(
                CircuitBreakerTripKind.FilterBlocked,
                "FILTER_BLOCKED",
                "وب‌سرویس به دلیل فیلترینگ مسدود شده است.",
                "Web service access is blocked due to content filtering.",
                false,
                false),
            NikSmsBlockType.ApiKeyNotExist or NikSmsBlockType.AuthenticateError => new(
                CircuitBreakerTripKind.Authentication,
                "AUTH_FAILED",
                "کلید API نامعتبر یا احراز هویت ناموفق است.",
                "Invalid API key or authentication failure.",
                false,
                false),
            NikSmsBlockType.ApiStatus or NikSmsBlockType.PanelStatus or NikSmsBlockType.IpBlocked
                or NikSmsBlockType.CountryBlocked or NikSmsBlockType.ServiceTypeBlock or NikSmsBlockType.ApiTypeBlock => new(
                CircuitBreakerTripKind.PanelOrApiBlocked,
                blockType.ToString().ToUpperInvariant(),
                $"دسترسی وب‌سرویس یا پنل مسدود است ({blockType}).",
                $"Panel or web service access is blocked ({blockType}).",
                false,
                false),
            _ => default!
        };

        return descriptor is not null;
    }

    private static bool TryClassifyMessageStatus(NikSmsMessageStatus status, out TripDescriptor descriptor)
    {
        descriptor = status switch
        {
            NikSmsMessageStatus.InsufficientCredit => new(
                CircuitBreakerTripKind.InsufficientCredit,
                "INSUFFICIENT_CREDIT",
                "موجودی پنل برای ارسال پیامک کافی نیست. ارسال خودکار متوقف شد و پس از شارژ ادامه می‌یابد.",
                "Insufficient credit for sending SMS. Sending is auto-paused until credit is replenished.",
                true,
                false),
            NikSmsMessageStatus.PanelExpired => new(
                CircuitBreakerTripKind.PanelExpired,
                "PANEL_EXPIRED",
                "پنل کاربری منقضی شده است.",
                "Panel subscription has expired.",
                false,
                true),
            NikSmsMessageStatus.PanelIsBlocked or NikSmsMessageStatus.UserIsWaitForApprove or NikSmsMessageStatus.UserApiBlocked => new(
                CircuitBreakerTripKind.PanelOrApiBlocked,
                status.ToString().ToUpperInvariant(),
                $"وضعیت پنل اجازه ارسال نمی‌دهد ({status}).",
                $"Panel status prevents sending ({status}).",
                false,
                false),
            NikSmsMessageStatus.InvalidUserNameOrPass => new(
                CircuitBreakerTripKind.Authentication,
                "INVALID_CREDENTIALS",
                "کلید API یا مشخصات احراز هویت معتبر نیست.",
                "API credentials are invalid.",
                false,
                false),
            _ => default!
        };

        return descriptor is not null;
    }
}
