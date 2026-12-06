using NikSms.Connector.Core.Models;

namespace NikSms.Connector.NikSmsClient.Validation;

public static class SenderNumberResolver
{
    public static string? Resolve(string? rowSenderNumber, NikSmsSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var candidate = !string.IsNullOrWhiteSpace(rowSenderNumber)
            ? rowSenderNumber.Trim()
            : settings.DefaultSenderNumber?.Trim();

        if (string.IsNullOrWhiteSpace(candidate))
            return settings.OmitSenderNumberWhenEmpty ? null : string.Empty;

        return candidate;
    }
}
