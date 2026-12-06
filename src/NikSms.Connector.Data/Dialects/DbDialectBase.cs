using System.Data.Common;
using System.Text;
using System.Text.RegularExpressions;
using NikSms.Connector.Core.Enums;
using NikSms.Connector.Data.Abstractions;
using NikSms.Connector.Data.Models;
using NikSms.Connector.Data.Sql;

namespace NikSms.Connector.Data.Dialects;

internal abstract partial class DbDialectBase : IDbDialect
{
    protected const string SelectColumns = """
        id AS Id,
        recipient_phone AS RecipientPhone,
        message_text AS MessageText,
        sender_number AS SenderNumber,
        is_otp AS IsOtp,
        priority AS Priority,
        scheduled_at AS ScheduledAt,
        client_ref_id AS ClientRefId,
        created_at AS CreatedAt,
        state AS State,
        niksms_message_id AS NikSmsMessageId,
        niksms_operation_id AS NikSmsOperationId,
        delivery_status_code AS DeliveryStatusCode,
        delivery_status_text AS DeliveryStatusText,
        retry_count AS RetryCount,
        next_retry_at AS NextRetryAt,
        next_delivery_check_at AS NextDeliveryCheckAt,
        locked_until AS LockedUntil,
        worker_id AS WorkerId,
        sent_at AS SentAt,
        delivered_at AS DeliveredAt,
        updated_at AS UpdatedAt,
        error_code AS ErrorCode,
        error_message AS ErrorMessage
        """;

    [GeneratedRegex(@"@([A-Za-z_][A-Za-z0-9_]*)", RegexOptions.Compiled)]
    private static partial Regex ParamRegex();

    public abstract DatabaseEngine Engine { get; }
    public virtual string ParameterPrefix => "@";
    public virtual bool SupportsSingleStatementClaim => false;
    protected virtual string TrueLiteral => "1";
    protected virtual string FalseLiteral => "0";
    protected virtual string PendingWhereExtra => string.Empty;

    public abstract DbConnection CreateConnection(string connectionString);
    public abstract string QuoteIdentifier(string identifier);

    public virtual string FormatTableName(string? schema, string tableName)
    {
        var validTable = SqlIdentifierGuard.ValidateRequiredIdentifier(tableName, nameof(tableName));
        var validSchema = SqlIdentifierGuard.ValidateOptionalSchema(schema, nameof(schema));

        return validSchema is null || !((IDbDialect)this).SupportsSchema
            ? QuoteIdentifier(validTable)
            : $"{QuoteIdentifier(validSchema)}.{QuoteIdentifier(validTable)}";
    }

    public virtual object ToDbBool(bool value) => value;

    public abstract DbaScriptBundle GenerateDbaScripts(string? schema, string tableName, string agentUsername = "niksms_agent");
    public abstract IReadOnlyList<string> GetCreateTableStatements(string? schema, string tableName);

    public virtual string BuildTestConnectionSql() => "SELECT 1";

    public virtual string BuildSelectPermissionCheckSql(string qualifiedTable) =>
        $"SELECT COUNT(1) FROM {qualifiedTable} WHERE 1 = 0";

    public virtual string BuildUpdatePermissionCheckSql(string qualifiedTable) =>
        $"UPDATE {qualifiedTable} SET updated_at = updated_at WHERE id = -1";

    public virtual string BuildBeginClaimTransactionSql() => string.Empty;

    public virtual string BuildSingleStatementClaimPendingSql(string qualifiedTable) =>
        throw new NotSupportedException($"{Engine} uses transactional multi-step claim.");

    public virtual string BuildSingleStatementClaimExpiredSql(string qualifiedTable) =>
        throw new NotSupportedException($"{Engine} uses transactional multi-step claim.");

    public virtual string BuildSelectClaimIdsPendingSql(string qualifiedTable) =>
        throw new NotSupportedException($"{Engine} uses single-statement claim.");

    public virtual string BuildSelectClaimIdsExpiredSql(string qualifiedTable) =>
        throw new NotSupportedException($"{Engine} uses single-statement claim.");

    public virtual string BuildUpdateClaimedIdsSql(string qualifiedTable) =>
        throw new NotSupportedException($"{Engine} uses single-statement claim.");

    public virtual string BuildSelectByIdsSql(string qualifiedTable) =>
        ApplyParamPrefix($"""
            SELECT {SelectColumns}
            FROM {qualifiedTable}
            WHERE id IN @ids
            ORDER BY priority DESC, id ASC
            """);

    public virtual string BuildSelectDueForDeliverySql(string qualifiedTable) =>
        ApplyParamPrefix($"""
            SELECT {SelectColumns}
            FROM {qualifiedTable}
            WHERE state = 2
              AND niksms_message_id IS NOT NULL
              AND (next_delivery_check_at IS NULL OR next_delivery_check_at <= @nowUtc)
              AND (sent_at IS NULL OR sent_at >= @minSentAtUtc)
            ORDER BY next_delivery_check_at ASC, id ASC
            {BuildLimitOnlyClause("@batchSize")}
            """);

    public virtual string BuildMarkSentSql(string qualifiedTable) =>
        ApplyParamPrefix($"""
            UPDATE {qualifiedTable}
            SET state = 2,
                niksms_message_id = @nikSmsMessageId,
                niksms_operation_id = @nikSmsOperationId,
                sent_at = @sentAtUtc,
                next_delivery_check_at = @nextDeliveryCheckAtUtc,
                locked_until = NULL,
                worker_id = NULL,
                error_code = NULL,
                error_message = NULL,
                updated_at = @nowUtc
            WHERE id = @id
            """);

    public virtual string BuildMarkRetrySql(string qualifiedTable) =>
        ApplyParamPrefix($"""
            UPDATE {qualifiedTable}
            SET state = 0,
                retry_count = @retryCount,
                next_retry_at = @nextRetryAtUtc,
                error_code = @errorCode,
                error_message = @errorMessage,
                locked_until = NULL,
                worker_id = NULL,
                updated_at = @nowUtc
            WHERE id = @id
            """);

    public virtual string BuildMarkFailedSql(string qualifiedTable) =>
        ApplyParamPrefix($"""
            UPDATE {qualifiedTable}
            SET state = 5,
                error_code = @errorCode,
                error_message = @errorMessage,
                locked_until = NULL,
                worker_id = NULL,
                updated_at = @nowUtc
            WHERE id = @id
            """);

    public virtual string BuildMarkDeliveryUpdateSql(string qualifiedTable) =>
        ApplyParamPrefix($"""
            UPDATE {qualifiedTable}
            SET state = @newState,
                delivery_status_code = @deliveryStatusCode,
                delivery_status_text = @deliveryStatusText,
                next_delivery_check_at = @nextDeliveryCheckAtUtc,
                delivered_at = COALESCE(@deliveredAtUtc, delivered_at),
                updated_at = @nowUtc
            WHERE id = @id
            """);

    public virtual string BuildGetQueueStatsSql(string qualifiedTable) =>
        $"""
        SELECT
            COALESCE(SUM(CASE WHEN state = 0 AND is_otp = {TrueLiteral} THEN 1 ELSE 0 END), 0) AS PendingOtp,
            COALESCE(SUM(CASE WHEN state = 0 AND is_otp = {FalseLiteral} THEN 1 ELSE 0 END), 0) AS PendingBulk,
            COALESCE(SUM(CASE WHEN state = 1 THEN 1 ELSE 0 END), 0) AS Processing,
            COALESCE(SUM(CASE WHEN state = 2 THEN 1 ELSE 0 END), 0) AS Sent,
            COALESCE(SUM(CASE WHEN state = 3 THEN 1 ELSE 0 END), 0) AS Delivered,
            COALESCE(SUM(CASE WHEN state = 4 THEN 1 ELSE 0 END), 0) AS Undelivered,
            COALESCE(SUM(CASE WHEN state = 5 THEN 1 ELSE 0 END), 0) AS Failed,
            COALESCE(SUM(CASE WHEN state = 6 THEN 1 ELSE 0 END), 0) AS Canceled
        FROM {qualifiedTable}
        """;

    public virtual (string CountSql, string PageSql) BuildQueryMessagesSql(string qualifiedTable, OutboxQueryFilter filter)
    {
        var where = new StringBuilder(" WHERE 1 = 1");

        if (filter.State.HasValue)
            where.Append(" AND state = @state");
        if (filter.IsOtp.HasValue)
            where.Append(" AND is_otp = @isOtp");
        if (!string.IsNullOrWhiteSpace(filter.Search))
            where.Append(" AND (LOWER(recipient_phone) LIKE @searchPattern OR LOWER(COALESCE(client_ref_id, '')) LIKE @searchPattern OR LOWER(COALESCE(niksms_message_id, '')) LIKE @searchPattern)");
        if (filter.FromUtc.HasValue)
            where.Append(" AND created_at >= @fromUtc");
        if (filter.ToUtc.HasValue)
            where.Append(" AND created_at <= @toUtc");

        var whereClause = where.ToString();
        var countSql = ApplyParamPrefix($"SELECT COUNT(1) FROM {qualifiedTable}{whereClause}");
        var pageSql = ApplyParamPrefix($"""
            SELECT {SelectColumns}
            FROM {qualifiedTable}{whereClause}
            ORDER BY id DESC
            {BuildPagedClause("@limit", "@offset")}
            """);

        return (countSql, pageSql);
    }

    public virtual string BuildRetryFailedSql(string qualifiedTable, bool byIds)
    {
        var idClause = byIds ? " AND id IN @ids" : string.Empty;
        return ApplyParamPrefix($"""
            UPDATE {qualifiedTable}
            SET state = 0,
                retry_count = 0,
                next_retry_at = @nowUtc,
                error_code = NULL,
                error_message = NULL,
                locked_until = NULL,
                worker_id = NULL,
                updated_at = @nowUtc
            WHERE state = 5{idClause}
            """);
    }

    public virtual string BuildCancelPendingSql(string qualifiedTable, bool byIds)
    {
        var idClause = byIds ? " AND id IN @ids" : string.Empty;
        return ApplyParamPrefix($"""
            UPDATE {qualifiedTable}
            SET state = 6,
                locked_until = NULL,
                worker_id = NULL,
                updated_at = @nowUtc
            WHERE state = 0{idClause}
            """);
    }

    public abstract string BuildInsertTestMessageSql(string qualifiedTable);

    public virtual string BuildSelectByIdSql(string qualifiedTable) =>
        ApplyParamPrefix($"SELECT {SelectColumns} FROM {qualifiedTable} WHERE id = @id");

    public virtual IReadOnlyDictionary<string, string> BuildTransparencyQueries(string qualifiedTable)
    {
        var queries = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["PermissionCheckSelect"] = BuildSelectPermissionCheckSql(qualifiedTable),
            ["PermissionCheckUpdate"] = BuildUpdatePermissionCheckSql(qualifiedTable),
            ["ClaimPending"] = SupportsSingleStatementClaim
                ? BuildSingleStatementClaimPendingSql(qualifiedTable)
                : $"{BuildSelectClaimIdsPendingSql(qualifiedTable)};\n{BuildUpdateClaimedIdsSql(qualifiedTable)};",
            ["ClaimExpiredLease"] = SupportsSingleStatementClaim
                ? BuildSingleStatementClaimExpiredSql(qualifiedTable)
                : $"{BuildSelectClaimIdsExpiredSql(qualifiedTable)};\n{BuildUpdateClaimedIdsSql(qualifiedTable)};",
            ["MarkSent"] = BuildMarkSentSql(qualifiedTable),
            ["MarkRetry"] = BuildMarkRetrySql(qualifiedTable),
            ["MarkFailed"] = BuildMarkFailedSql(qualifiedTable),
            ["SelectDueForDelivery"] = BuildSelectDueForDeliverySql(qualifiedTable),
            ["MarkDeliveryUpdate"] = BuildMarkDeliveryUpdateSql(qualifiedTable),
            ["GetQueueStats"] = BuildGetQueueStatsSql(qualifiedTable)
        };
        return queries;
    }

    protected virtual string BuildLimitOnlyClause(string limitParam) => $"LIMIT {limitParam}";

    protected virtual string BuildPagedClause(string limitParam, string offsetParam) =>
        $"LIMIT {limitParam} OFFSET {offsetParam}";

    protected string ApplyParamPrefix(string sql) =>
        ParameterPrefix == "@" ? sql : ParamRegex().Replace(sql, $"{ParameterPrefix}$1");
}
