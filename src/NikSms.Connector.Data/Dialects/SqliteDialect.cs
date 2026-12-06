using System.Data.Common;
using Microsoft.Data.Sqlite;
using NikSms.Connector.Core.Enums;
using NikSms.Connector.Data.Models;
using NikSms.Connector.Data.Sql;

namespace NikSms.Connector.Data.Dialects;

internal sealed class SqliteDialect : DbDialectBase
{
    public override DatabaseEngine Engine => DatabaseEngine.Sqlite;
    public override bool SupportsSingleStatementClaim => false;

    public override DbConnection CreateConnection(string connectionString) => new SqliteConnection(connectionString);

    public override string QuoteIdentifier(string identifier) => $"\"{identifier}\"";

    public override string BuildBeginClaimTransactionSql() => "PRAGMA busy_timeout = 5000;";

    public override IReadOnlyList<string> GetCreateTableStatements(string? schema, string tableName)
    {
        var validTable = SqlIdentifierGuard.ValidateRequiredIdentifier(tableName, nameof(tableName));
        var qualified = FormatTableName(schema, validTable);

        var createTable = $"""
            CREATE TABLE IF NOT EXISTS {qualified} (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                recipient_phone TEXT NOT NULL,
                message_text TEXT NOT NULL,
                sender_number TEXT NULL,
                is_otp INTEGER NOT NULL DEFAULT 0,
                priority INTEGER NOT NULL DEFAULT 0,
                scheduled_at TEXT NULL,
                client_ref_id TEXT NULL,
                created_at TEXT NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                state INTEGER NOT NULL DEFAULT 0,
                niksms_message_id TEXT NULL,
                niksms_operation_id TEXT NULL,
                delivery_status_code INTEGER NULL,
                delivery_status_text TEXT NULL,
                retry_count INTEGER NOT NULL DEFAULT 0,
                next_retry_at TEXT NULL,
                next_delivery_check_at TEXT NULL,
                locked_until TEXT NULL,
                worker_id TEXT NULL,
                sent_at TEXT NULL,
                delivered_at TEXT NULL,
                updated_at TEXT NULL,
                error_code TEXT NULL,
                error_message TEXT NULL
            );
            """;

        var pendingIdx = $"""
            CREATE INDEX IF NOT EXISTS ix_{validTable}_pending
            ON {qualified} (state, is_otp, priority DESC, scheduled_at, next_retry_at, id)
            WHERE state IN (0, 1);
            """;

        var deliveryIdx = $"""
            CREATE INDEX IF NOT EXISTS ix_{validTable}_delivery
            ON {qualified} (next_delivery_check_at, sent_at)
            WHERE state = 2;
            """;

        return [createTable, pendingIdx, deliveryIdx];
    }

    public override DbaScriptBundle GenerateDbaScripts(string? schema, string tableName, string agentUsername = "niksms_agent")
    {
        var qualified = FormatTableName(schema, tableName);
        var ddl = string.Join("\n\n", GetCreateTableStatements(schema, tableName));
        const string grant = """
            -- SQLite does not support per-user table GRANTs.
            -- Restrict OS file permissions (chmod 660) on the SQLite database file and directory
            -- so only your application user and the connector service account can access it.
            """;

        return new DbaScriptBundle(Engine, qualified, ddl, grant);
    }

    public override string BuildSelectClaimIdsPendingSql(string qualifiedTable) =>
        $"""
        SELECT id
        FROM {qualifiedTable}
        WHERE state = 0
          AND is_otp = @isOtp
          AND (scheduled_at IS NULL OR datetime(scheduled_at) <= datetime(@nowUtc))
          AND (next_retry_at IS NULL OR datetime(next_retry_at) <= datetime(@nowUtc))
        ORDER BY priority DESC, id ASC
        LIMIT @batchSize
        """;

    public override string BuildSelectClaimIdsExpiredSql(string qualifiedTable) =>
        $"""
        SELECT id
        FROM {qualifiedTable}
        WHERE state = 1
          AND locked_until IS NOT NULL
          AND datetime(locked_until) < datetime(@nowUtc)
        ORDER BY locked_until ASC, id ASC
        LIMIT @batchSize
        """;

    public override string BuildSelectDueForDeliverySql(string qualifiedTable) =>
        $"""
        SELECT {SelectColumns}
        FROM {qualifiedTable}
        WHERE state = 2
          AND niksms_message_id IS NOT NULL
          AND (next_delivery_check_at IS NULL OR datetime(next_delivery_check_at) <= datetime(@nowUtc))
          AND (sent_at IS NULL OR datetime(sent_at) >= datetime(@minSentAtUtc))
        ORDER BY next_delivery_check_at ASC, id ASC
        LIMIT @batchSize
        """;

    public override string BuildUpdateClaimedIdsSql(string qualifiedTable) =>
        $"""
        UPDATE {qualifiedTable}
        SET updated_at = CASE WHEN state = 1 THEN updated_at ELSE @nowUtc END,
            state = 1,
            locked_until = @lockedUntilUtc,
            worker_id = @workerId,
            niksms_message_id = CASE
                WHEN niksms_message_id IS NULL OR niksms_message_id = '' THEN
                    lower(
                        hex(randomblob(4)) || '-' ||
                        hex(randomblob(2)) || '-4' ||
                        substr(hex(randomblob(2)), 2) || '-' ||
                        substr('89ab', abs(random()) % 4 + 1, 1) ||
                        substr(hex(randomblob(2)), 2) || '-' ||
                        hex(randomblob(6))
                    )
                ELSE niksms_message_id
            END
        WHERE id IN @ids
        """;

    public override string BuildInsertTestMessageSql(string qualifiedTable) =>
        $"""
        INSERT INTO {qualifiedTable} (recipient_phone, message_text, sender_number, is_otp, client_ref_id, created_at, updated_at)
        VALUES (@recipientPhone, @messageText, @senderNumber, @isOtp, @clientRefId, @nowUtc, @nowUtc);
        SELECT last_insert_rowid();
        """;
}
