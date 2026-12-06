using System.Collections.Frozen;

namespace NikSms.Connector.Core.Enums;

/// <summary>
/// Delivery status codes returned by NikSms <c>sms/status/niksms</c> endpoint.
/// Exact byte mapping matches <c>Kendez.NikSms.WebService.Abstraction.Types.SmsStatus</c>.
/// </summary>
public enum NikSmsDeliveryStatus : byte
{
    NotFound = 0,
    DoNotSend = 1,
    InQueue = 2,
    Sent = 3,
    InsufficientCredit = 4,
    Block = 6,
    NotDeliverdCanceled = 8,
    NotDeliverdSmsAdvertisingBlock = 9,
    NotDeliverdBlackList = 10,
    NotDeliverdDelay = 11,
    NotDeliverdNoViber = 13,
    NotDeliverdFiltering = 14,
    WaitingForRecheckInOprator = 15,
    OpratorFault = 16,
    NotDeliveredBlocked = 17,
    SendedButStatusNotUpdated = 18,
    NotDeliveredDuplicate = 19,
    NotDeliveredBlockPanel = 20,
    NotDeliveredUnknownNumber = 21,
    WaitingForDeliveryBeforeSend = 22,
    NotDeliveredUnAccessible = 23,
    NotDeliveredNotAnswered = 24,
    NotDeliveredLineIsBusy = 25,
    NotDeliverTCTFiltering = 26,
    NotDeliverForbiddenTime = 27,
    NotDeliverdSmsAdvertisingBlockOperator = 28,
    Unknown = 29
}

public sealed record NikSmsDeliveryStatusInfo(
    byte Code,
    bool IsTerminal,
    bool IsDelivered,
    string DescriptionFa,
    string DescriptionEn)
{
    public string GetDescription(string? language) =>
        string.Equals(language, "en", StringComparison.OrdinalIgnoreCase)
            ? DescriptionEn
            : DescriptionFa;

    private static readonly FrozenDictionary<byte, NikSmsDeliveryStatusInfo> Map =
        new Dictionary<byte, NikSmsDeliveryStatusInfo>
        {
            [(byte)NikSmsDeliveryStatus.NotFound] = new(0, false, false, "در صف ثبت / یافت نشد", "Not found / awaiting registration"),
            [(byte)NikSmsDeliveryStatus.DoNotSend] = new(1, false, false, "در انتظار زمان ارسال", "Scheduled for future send"),
            [(byte)NikSmsDeliveryStatus.InQueue] = new(2, false, false, "در صف ارسال", "In queue"),
            [(byte)NikSmsDeliveryStatus.Sent] = new(3, true, true, "ارسال و تحویل شد", "Sent / Delivered"),
            [(byte)NikSmsDeliveryStatus.InsufficientCredit] = new(4, true, false, "عدم ارسال - موجودی ناکافی", "Undelivered - Insufficient credit"),
            [(byte)NikSmsDeliveryStatus.Block] = new(6, true, false, "مسدود شده", "Blocked"),
            [(byte)NikSmsDeliveryStatus.NotDeliverdCanceled] = new(8, true, false, "تحویل نشده - لغو شده", "Undelivered - Canceled"),
            [(byte)NikSmsDeliveryStatus.NotDeliverdSmsAdvertisingBlock] = new(9, true, false, "تحویل نشده - مسدودی پیامک تبلیغاتی", "Undelivered - Advertising SMS blocked"),
            [(byte)NikSmsDeliveryStatus.NotDeliverdBlackList] = new(10, true, false, "تحویل نشده - بلک‌لیست مخابرات", "Undelivered - Blacklist"),
            [(byte)NikSmsDeliveryStatus.NotDeliverdDelay] = new(11, true, false, "تحویل نشده - تاخیر مجاز", "Undelivered - Delivery delay timeout"),
            [(byte)NikSmsDeliveryStatus.NotDeliverdNoViber] = new(13, true, false, "تحویل نشده - شماره نامعتبر پیام‌رسان", "Undelivered - Invalid messaging target"),
            [(byte)NikSmsDeliveryStatus.NotDeliverdFiltering] = new(14, true, false, "تحویل نشده - فیلترینگ پیامک", "Undelivered - SMS filtering"),
            [(byte)NikSmsDeliveryStatus.WaitingForRecheckInOprator] = new(15, false, false, "در انتظار بررسی مجدد اپراتور", "Waiting for operator recheck"),
            [(byte)NikSmsDeliveryStatus.OpratorFault] = new(16, true, false, "خطای اپراتور / خارج از لیست مجاز", "Operator fault / not permitted"),
            [(byte)NikSmsDeliveryStatus.NotDeliveredBlocked] = new(17, true, false, "ارسال نشده - مسدودی نامشخص", "Undelivered - Blocked"),
            [(byte)NikSmsDeliveryStatus.SendedButStatusNotUpdated] = new(18, false, false, "ارسال‌شده - در انتظار بروزرسانی وضعیت", "Sent - status update pending"),
            [(byte)NikSmsDeliveryStatus.NotDeliveredDuplicate] = new(19, true, false, "تحویل نشده - پیام تکراری", "Undelivered - Duplicate"),
            [(byte)NikSmsDeliveryStatus.NotDeliveredBlockPanel] = new(20, true, false, "تحویل نشده - مسدودی پنل", "Undelivered - Panel blocked"),
            [(byte)NikSmsDeliveryStatus.NotDeliveredUnknownNumber] = new(21, true, false, "تحویل نشده - شماره نادرست", "Undelivered - Unknown number"),
            [(byte)NikSmsDeliveryStatus.WaitingForDeliveryBeforeSend] = new(22, false, false, "در صف ارسال مخابرات", "Waiting for operator delivery"),
            [(byte)NikSmsDeliveryStatus.NotDeliveredUnAccessible] = new(23, true, false, "تحویل نشده - عدم دسترسی به گوشی", "Undelivered - Unreachable"),
            [(byte)NikSmsDeliveryStatus.NotDeliveredNotAnswered] = new(24, true, false, "تحویل نشده - عدم پاسخ", "Undelivered - Not answered"),
            [(byte)NikSmsDeliveryStatus.NotDeliveredLineIsBusy] = new(25, true, false, "تحویل نشده - خط مشغول", "Undelivered - Line busy"),
            [(byte)NikSmsDeliveryStatus.NotDeliverTCTFiltering] = new(26, true, false, "تحویل نشده - فیلترینگ مخابرات", "Undelivered - Operator filtering"),
            [(byte)NikSmsDeliveryStatus.NotDeliverForbiddenTime] = new(27, true, false, "عدم ارسال - ساعت غیرمجاز", "Undelivered - Forbidden hours"),
            [(byte)NikSmsDeliveryStatus.NotDeliverdSmsAdvertisingBlockOperator] = new(28, true, false, "تحویل نشده - مسدودی تبلیغاتی اپراتور", "Undelivered - Operator advertising block"),
            [(byte)NikSmsDeliveryStatus.Unknown] = new(29, false, false, "وضعیت نامشخص", "Unknown status")
        }.ToFrozenDictionary();

    /// <summary>
    /// Resolves status metadata for a raw NikSms <c>SmsStatus</c> byte code.
    /// </summary>
    public static NikSmsDeliveryStatusInfo Resolve(byte statusCode) =>
        Map.TryGetValue(statusCode, out var info)
            ? info
            : new NikSmsDeliveryStatusInfo(
                statusCode,
                false,
                false,
                $"وضعیت ناشناخته ({statusCode})",
                $"Unknown status ({statusCode})");
}
