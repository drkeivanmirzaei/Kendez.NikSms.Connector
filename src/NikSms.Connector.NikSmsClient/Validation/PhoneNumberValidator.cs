using System.Text;

namespace NikSms.Connector.NikSmsClient.Validation;

/// <summary>
/// Normalizes Persian/Arabic digits and validates Iranian mobile numbers before batching,
/// preventing a single bad row from rejecting an entire Group/PTP request.
/// </summary>
public static class PhoneNumberValidator
{
    public static string NormalizeDigits(string? mobile)
    {
        if (string.IsNullOrWhiteSpace(mobile))
            return string.Empty;

        var sb = new StringBuilder(mobile.Length);
        foreach (var ch in mobile)
        {
            if (ch >= '۰' && ch <= '۹')
                sb.Append((char)('0' + (ch - '۰')));
            else if (ch >= '٠' && ch <= '٩')
                sb.Append((char)('0' + (ch - '٠')));
            else if ((ch >= '0' && ch <= '9') || ch == '+')
                sb.Append(ch);
        }
        return sb.ToString();
    }

    public static bool TryNormalizeIranMobile(string? input, out string normalized)
    {
        normalized = string.Empty;
        var digits = NormalizeDigits(input);
        if (string.IsNullOrEmpty(digits))
            return false;

        if (digits.StartsWith('+'))
        {
            digits = digits[1..];
            if (digits.Contains('+'))
                return false;

            if (digits.Length == 12 && digits.StartsWith("989", StringComparison.Ordinal))
                digits = "0" + digits[2..];
            else
                return false;
        }
        else if (digits.Contains('+'))
        {
            return false;
        }
        else if (digits.Length == 14 && digits.StartsWith("00989", StringComparison.Ordinal))
        {
            digits = "0" + digits[4..];
        }
        else if (digits.Length == 12 && digits.StartsWith("989", StringComparison.Ordinal))
        {
            digits = "0" + digits[2..];
        }
        else if (digits.Length == 10 && digits.StartsWith('9'))
        {
            digits = "0" + digits;
        }

        if (digits.Length != 11 || !digits.StartsWith("09", StringComparison.Ordinal))
            return false;

        for (var i = 0; i < digits.Length; i++)
        {
            if (digits[i] < '0' || digits[i] > '9')
                return false;
        }

        normalized = digits;
        return true;
    }
}
