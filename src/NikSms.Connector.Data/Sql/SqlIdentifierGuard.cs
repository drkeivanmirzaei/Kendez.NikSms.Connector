using System.Text.RegularExpressions;

namespace NikSms.Connector.Data.Sql;

/// <summary>
/// Strictly validates user-configured schema and table names before embedding them into dialect SQL.
/// </summary>
public static partial class SqlIdentifierGuard
{
    public const string DefaultTableName = "niksms_outbox";

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]{0,63}$", RegexOptions.Compiled)]
    private static partial Regex SafeIdentifierRegex();

    public static bool IsValidIdentifier(string? identifier) =>
        !string.IsNullOrWhiteSpace(identifier) && SafeIdentifierRegex().IsMatch(identifier);

    public static string ValidateRequiredIdentifier(string? identifier, string parameterName)
    {
        if (!IsValidIdentifier(identifier))
            throw new ArgumentException(
                $"Invalid SQL identifier '{identifier}'. Must match ^[A-Za-z_][A-Za-z0-9_]{{0,63}}$.",
                parameterName);

        return identifier!;
    }

    public static string? ValidateOptionalSchema(string? schema, string parameterName = "schema")
    {
        if (string.IsNullOrWhiteSpace(schema))
            return null;

        var trimmed = schema.Trim();
        if (!IsValidIdentifier(trimmed))
            throw new ArgumentException(
                $"Invalid SQL schema identifier '{schema}'. Must match ^[A-Za-z_][A-Za-z0-9_]{{0,63}}$.",
                parameterName);

        return trimmed;
    }
}
