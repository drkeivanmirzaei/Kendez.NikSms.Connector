namespace NikSms.Connector.Core.Enums;

/// <summary>
/// Supported relational database engines for the customer outbox table.
/// </summary>
public enum DatabaseEngine
{
    SqlServer = 1,
    PostgreSql = 2,
    MySql = 3,
    Oracle = 4,
    Sqlite = 5
}
