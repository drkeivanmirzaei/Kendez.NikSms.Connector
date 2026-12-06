using System.Text.RegularExpressions;

namespace NikSms.Connector.Core.Logging;

/// <summary>
/// Redacts API keys and database credentials before logs are written to memory or disk.
/// </summary>
public static partial class SecretRedactor
{
    private const string Mask = "***REDACTED***";

    public static string Redact(string? input)
    {
        if (string.IsNullOrEmpty(input))
            return string.Empty;

        var result = JsonApiKeyRegex().Replace(input, $"$1{Mask}$3");
        result = KeyValueSecretRegex().Replace(result, $"$1{Mask}");
        result = ConnectionStringPasswordRegex().Replace(result, $"$1{Mask}");
        result = UriPasswordRegex().Replace(result, $"$1{Mask}@");
        return result;
    }

    [GeneratedRegex("""(["']?(?:api[_-]?key|x-api-key|token|secret)["']?\s*[:=]\s*["']?)([^"'\s,;}{]+)(["']?)""", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex JsonApiKeyRegex();

    [GeneratedRegex(@"\b(api[_-]?key|x-api-key)\s*=\s*([^\s;&]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex KeyValueSecretRegex();

    [GeneratedRegex(@"\b((?:password|pwd|pass)\s*=\s*)([^;""']+)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex ConnectionStringPasswordRegex();

    [GeneratedRegex(@"(://[^:\s/@]+:)([^@\s]+)@", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex UriPasswordRegex();
}
