using System.Data.Common;
using MySqlConnector;
using NikSms.Connector.Core.Enums;
using NikSms.Connector.Data.Abstractions;
using NikSms.Connector.Data.Models;
using NikSms.Connector.Data.Sql;

namespace NikSms.Connector.Data.Dialects;

internal sealed class MySqlDialect : DbDialectBase
{
    public override DatabaseEngine Engine => DatabaseEngine.MySql;
    public override bool SupportsSingleStatementClaim => false;

    public override DbConnection CreateConnection(string connectionString) => new MySqlConnection(connectionString);

    public override string QuoteIdentifier(string identifier) => $"`{identifier}`";

    public override IReadOnlyList<string> GetCreateTableStatements(string? schema, string tableName)
    {
        var validTable = SqlIdentifierGuard.ValidateRequiredIdentifier(tableName, nameof(tableName));
        var qualified = FormatTableName(schema, validTable);

        var createTable = $"""
            CREATE TABLE IF NOT EXISTS {qualified} (
                id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
                recipient_phone VARCHAR(32) NOT NULL,
                message_text TEXT NOT NULL,
                sender_number VARCHAR(32) NULL,
                is_otp TINYINT(1) NOT NULL DEFAULT 0,
                priority SMALLINT NOT NULL DEFAULT 0,
                scheduled_at DATETIME(3) NULL,
                client_ref_id VARCHAR(100) NULL,
                created_at DATETIME(3) NOT NULL DEFAULT CURRENT_TIMESTAMP(3),
                state SMALLINT NOT NULL DEFAULT 0,
                niksms_message_id VARCHAR(64) NULL,
                niksms_operation_id VARCHAR(64) NULL,
                delivery_status_code SMALLINT NULL,
                delivery_status_text VARCHAR(128) NULL,
                retry_count INT NOT NULL DEFAULT 0,
                next_retry_at DATETIME(3) NULL,
                next_delivery_check_at DATETIME(3) NULL,
                locked_until DATETIME(3) NULL,
                worker_id VARCHAR(64) NULL,
                sent_at DATETIME(3) NULL,
                delivered_at DATETIME(3) NULL,
                updated_at DATETIME(3) NULL,
                error_code VARCHAR(64) NULL,
                error_message VARCHAR(500) NULL,
                INDEX ix_{validTable}_pending (state, is_otp, priority DESC, scheduled_at, next_retry_at, id),
                INDEX ix_{validTable}_delivery (state, next_delivery_check_at, sent_at)
            ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;
            """;

        return [createTable];
    }

    public override DbaScriptBundle GenerateDbaScripts(string? schema, string tableName, string agentUsername = "niksms_agent")
    {
        var validUser = SqlIdentifierGuard.ValidateRequiredIdentifier(agentUsername, nameof(agentUsername));
        var qualified = FormatTableName(schema, tableName);
        var ddl = string.Join("\n\n", GetCreateTableStatements(schema, tableName));
        var target = ((IDbDialect)this).SupportsSchema && !string.IsNullOrWhiteSpace(schema)
            ? qualified
            : $"your_database.{QuoteIdentifier(SqlIdentifierGuard.ValidateRequiredIdentifier(tableName, nameof(tableName)))}";

        var grant = $"""
            -- Create least-privilege MySQL / MariaDB user for NikSms Connector
            CREATE USER '{validUser}'@'%' IDENTIFIED BY 'REPLACE_WITH_STRONG_PASSWORD';
            -- Grant ONLY SELECT and UPDATE on the outbox table
            GRANT SELECT, UPDATE ON {target} TO '{validUser}'@'%';
            FLUSH PRIVILEGES;
            """;

        return new DbaScriptBundle(Engine, qualified, ddl, grant);
    }

    public override string BuildSelectClaimIdsPendingSql(string qualifiedTable) =>
        $"""
        SELECT id
        FROM {qualifiedTable}
        WHERE state = 0
          AND is_otp = @isOtp
          AND (scheduled_at IS NULL OR scheduled_at <= @nowUtc)
          AND (next_retry_at IS NULL OR next_retry_at <= @nowUtc)
        ORDER BY priority DESC, id ASC
        LIMIT @batchSize
        FOR UPDATE SKIP LOCKED
        """;

    public override string BuildSelectClaimIdsExpiredSql(string qualifiedTable) =>
        $"""
        SELECT id
        FROM {qualifiedTable}
        WHERE state = 1
          AND locked_until IS NOT NULL
          AND locked_until < @nowUtc
        ORDER BY locked_until ASC, id ASC
        LIMIT @batchSize
        FOR UPDATE SKIP LOCKED
        """;

    public override string BuildUpdateClaimedIdsSql(string qualifiedTable) =>
        $"""
        UPDATE {qualifiedTable}
        SET updated_at = CASE WHEN state = 1 THEN updated_at ELSE @nowUtc END,
            state = 1,
            locked_until = @lockedUntilUtc,
            worker_id = @workerId,
            niksms_message_id = CASE
                WHEN niksms_message_id IS NULL OR niksms_message_id = '' THEN UUID()
                ELSE niksms_message_id
            END
        WHERE id IN @ids
        """;

    public override string BuildInsertTestMessageSql(string qualifiedTable) =>
        $"""
        INSERT INTO {qualifiedTable} (recipient_phone, message_text, sender_number, is_otp, client_ref_id, created_at, updated_at)
        VALUES (@recipientPhone, @messageText, @senderNumber, @isOtp, @clientRefId, @nowUtc, @nowUtc);
        SELECT LAST_INSERT_ID();
        """;
}
