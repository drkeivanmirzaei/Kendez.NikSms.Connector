using System.Data.Common;
using NikSms.Connector.Core.Enums;
using NikSms.Connector.Data.Models;

namespace NikSms.Connector.Data.Abstractions;

/// <summary>
/// Database-engine-specific SQL generator and ADO.NET connection factory.
/// </summary>
public interface IDbDialect
{
    DatabaseEngine Engine { get; }
    string ParameterPrefix { get; }
    bool SupportsSingleStatementClaim { get; }
    bool NeedsExplicitTransactionForClaim => !SupportsSingleStatementClaim;
    bool SupportsSchema => Engine != DatabaseEngine.Sqlite;

    DbConnection CreateConnection(string connectionString);
    string QuoteIdentifier(string identifier);
    string FormatTableName(string? schema, string tableName);
    object ToDbBool(bool value);

    DbaScriptBundle GenerateDbaScripts(string? schema, string tableName, string agentUsername = "niksms_agent");
    IReadOnlyList<string> GetCreateTableStatements(string? schema, string tableName);

    string BuildTestConnectionSql();
    string BuildSelectPermissionCheckSql(string qualifiedTable);
    string BuildUpdatePermissionCheckSql(string qualifiedTable);
    string BuildBeginClaimTransactionSql();

    string BuildSingleStatementClaimPendingSql(string qualifiedTable);
    string BuildSingleStatementClaimExpiredSql(string qualifiedTable);
    string BuildSelectClaimIdsPendingSql(string qualifiedTable);
    string BuildSelectClaimIdsExpiredSql(string qualifiedTable);
    string BuildUpdateClaimedIdsSql(string qualifiedTable);
    string BuildSelectByIdsSql(string qualifiedTable);

    string BuildSelectDueForDeliverySql(string qualifiedTable);
    string BuildMarkSentSql(string qualifiedTable);
    string BuildMarkRetrySql(string qualifiedTable);
    string BuildMarkFailedSql(string qualifiedTable);
    string BuildMarkDeliveryUpdateSql(string qualifiedTable);
    string BuildGetQueueStatsSql(string qualifiedTable);
    (string CountSql, string PageSql) BuildQueryMessagesSql(string qualifiedTable, OutboxQueryFilter filter);
    string BuildRetryFailedSql(string qualifiedTable, bool byIds);
    string BuildCancelPendingSql(string qualifiedTable, bool byIds);
    string BuildInsertTestMessageSql(string qualifiedTable);
    string BuildSelectByIdSql(string qualifiedTable);
    IReadOnlyDictionary<string, string> BuildTransparencyQueries(string qualifiedTable);
}
