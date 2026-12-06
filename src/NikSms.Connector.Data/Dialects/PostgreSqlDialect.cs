using System.Data.Common;
using NikSms.Connector.Core.Enums;
using NikSms.Connector.Data.Models;
using NikSms.Connector.Data.Sql;
using Npgsql;

namespace NikSms.Connector.Data.Dialects;

internal sealed class PostgreSqlDialect : DbDialectBase
{
    public override DatabaseEngine Engine => DatabaseEngine.PostgreSql;
    public override bool SupportsSingleStatementClaim => true;
    protected override string TrueLiteral => "TRUE";
    protected override string FalseLiteral => "FALSE";

    public override DbConnection CreateConnection(string connectionString) => new NpgsqlConnection(connectionString);

    public override string QuoteIdentifier(string identifier) => $"\"{identifier}\"";

    public override IReadOnlyList<string> GetCreateTableStatements(string? schema, string tableName)
    {
        var validTable = SqlIdentifierGuard.ValidateRequiredIdentifier(tableName, nameof(tableName));
        var validSchema = SqlIdentifierGuard.ValidateOptionalSchema(schema) ?? "public";
        var qualified = $"{QuoteIdentifier(validSchema)}.{QuoteIdentifier(validTable)}";

        var createTable = $"""
            CREATE TABLE IF NOT EXISTS {qualified} (
                id BIGSERIAL PRIMARY KEY,
                recipient_phone VARCHAR(32) NOT NULL,
                message_text VARCHAR(2000) NOT NULL,
                sender_number VARCHAR(32) NULL,
                is_otp BOOLEAN NOT NULL DEFAULT FALSE,
                priority SMALLINT NOT NULL DEFAULT 0,
                scheduled_at TIMESTAMPTZ NULL,
                client_ref_id VARCHAR(100) NULL,
                created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
                state SMALLINT NOT NULL DEFAULT 0,
                niksms_message_id VARCHAR(64) NULL,
                niksms_operation_id VARCHAR(64) NULL,
                delivery_status_code SMALLINT NULL,
                delivery_status_text VARCHAR(128) NULL,
                retry_count INT NOT NULL DEFAULT 0,
                next_retry_at TIMESTAMPTZ NULL,
                next_delivery_check_at TIMESTAMPTZ NULL,
                locked_until TIMESTAMPTZ NULL,
                worker_id VARCHAR(64) NULL,
                sent_at TIMESTAMPTZ NULL,
                delivered_at TIMESTAMPTZ NULL,
                updated_at TIMESTAMPTZ NULL,
                error_code VARCHAR(64) NULL,
                error_message VARCHAR(500) NULL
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
        var validUser = SqlIdentifierGuard.ValidateRequiredIdentifier(agentUsername, nameof(agentUsername));
        var validSchema = SqlIdentifierGuard.ValidateOptionalSchema(schema) ?? "public";
        var validTable = SqlIdentifierGuard.ValidateRequiredIdentifier(tableName, nameof(tableName));
        var qualified = $"{QuoteIdentifier(validSchema)}.{QuoteIdentifier(validTable)}";

        var ddl = string.Join("\n\n", GetCreateTableStatements(validSchema, validTable));
        var grant = $"""
            -- Create least-privilege PostgreSQL role for NikSms Connector
            CREATE ROLE {QuoteIdentifier(validUser)} WITH LOGIN PASSWORD 'REPLACE_WITH_STRONG_PASSWORD';
            GRANT USAGE ON SCHEMA {QuoteIdentifier(validSchema)} TO {QuoteIdentifier(validUser)};
            -- Grant ONLY SELECT and UPDATE on the outbox table
            GRANT SELECT, UPDATE ON TABLE {qualified} TO {QuoteIdentifier(validUser)};
            """;

        return new DbaScriptBundle(Engine, qualified, ddl, grant);
    }

    public override string BuildSingleStatementClaimPendingSql(string qualifiedTable) =>
        $"""
        UPDATE {qualifiedTable} AS o
        SET state = 1,
            locked_until = @lockedUntilUtc,
            worker_id = @workerId,
            updated_at = @nowUtc,
            niksms_message_id = COALESCE(NULLIF(o.niksms_message_id, ''), gen_random_uuid()::text)
        FROM (
            SELECT id
            FROM {qualifiedTable}
            WHERE state = 0
              AND is_otp = @isOtp
              AND (scheduled_at IS NULL OR scheduled_at <= @nowUtc)
              AND (next_retry_at IS NULL OR next_retry_at <= @nowUtc)
            ORDER BY priority DESC, id ASC
            LIMIT @batchSize
            FOR UPDATE SKIP LOCKED
        ) AS cte
        WHERE o.id = cte.id
        RETURNING {BuildReturningColumns("o.")};
        """;

    public override string BuildSingleStatementClaimExpiredSql(string qualifiedTable) =>
        $"""
        UPDATE {qualifiedTable} AS o
        SET locked_until = @lockedUntilUtc,
            worker_id = @workerId,
            niksms_message_id = COALESCE(NULLIF(o.niksms_message_id, ''), gen_random_uuid()::text)
        FROM (
            SELECT id
            FROM {qualifiedTable}
            WHERE state = 1
              AND locked_until IS NOT NULL
              AND locked_until < @nowUtc
            ORDER BY locked_until ASC, id ASC
            LIMIT @batchSize
            FOR UPDATE SKIP LOCKED
        ) AS cte
        WHERE o.id = cte.id
        RETURNING {BuildReturningColumns("o.")};
        """;

    public override string BuildInsertTestMessageSql(string qualifiedTable) =>
        $"""
        INSERT INTO {qualifiedTable} (recipient_phone, message_text, sender_number, is_otp, client_ref_id, created_at, updated_at)
        VALUES (@recipientPhone, @messageText, @senderNumber, @isOtp, @clientRefId, @nowUtc, @nowUtc)
        RETURNING id;
        """;

    private static string BuildReturningColumns(string aliasPrefix) => string.Join(", ",
        SelectColumns.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => aliasPrefix + line.TrimEnd(',')));
}
