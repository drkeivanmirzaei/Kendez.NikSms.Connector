using System.Data.Common;
using Microsoft.Data.SqlClient;
using NikSms.Connector.Core.Enums;
using NikSms.Connector.Data.Models;
using NikSms.Connector.Data.Sql;

namespace NikSms.Connector.Data.Dialects;

internal sealed class SqlServerDialect : DbDialectBase
{
    public override DatabaseEngine Engine => DatabaseEngine.SqlServer;
    public override bool SupportsSingleStatementClaim => true;

    public override DbConnection CreateConnection(string connectionString) =>
        new SqlConnection(NormalizeConnectionString(connectionString));

    internal static string NormalizeConnectionString(string connectionString)
    {
        try
        {
            var builder = new SqlConnectionStringBuilder(connectionString);
            if (!builder.ShouldSerialize("TrustServerCertificate") && !builder.ShouldSerialize("Encrypt"))
            {
                builder.TrustServerCertificate = true;
            }
            return builder.ConnectionString;
        }
        catch
        {
            return connectionString;
        }
    }

    public override string QuoteIdentifier(string identifier) => $"[{identifier}]";

    public override IReadOnlyList<string> GetCreateTableStatements(string? schema, string tableName)
    {
        var validTable = SqlIdentifierGuard.ValidateRequiredIdentifier(tableName, nameof(tableName));
        var validSchema = SqlIdentifierGuard.ValidateOptionalSchema(schema) ?? "dbo";
        var qualified = $"{QuoteIdentifier(validSchema)}.{QuoteIdentifier(validTable)}";
        var objectNameLiteral = $"{validSchema}.{validTable}";

        var createTable = $"""
            IF OBJECT_ID(N'{objectNameLiteral}', N'U') IS NULL
            BEGIN
                CREATE TABLE {qualified}
                (
                    [id] BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                    [recipient_phone] VARCHAR(32) NOT NULL,
                    [message_text] NVARCHAR(2000) NOT NULL,
                    [sender_number] VARCHAR(32) NULL,
                    [is_otp] BIT NOT NULL CONSTRAINT [DF_{validTable}_is_otp] DEFAULT (0),
                    [priority] SMALLINT NOT NULL CONSTRAINT [DF_{validTable}_priority] DEFAULT (0),
                    [scheduled_at] DATETIME2(3) NULL,
                    [client_ref_id] VARCHAR(100) NULL,
                    [created_at] DATETIME2(3) NOT NULL CONSTRAINT [DF_{validTable}_created_at] DEFAULT (SYSUTCDATETIME()),
                    [state] SMALLINT NOT NULL CONSTRAINT [DF_{validTable}_state] DEFAULT (0),
                    [niksms_message_id] VARCHAR(64) NULL,
                    [niksms_operation_id] VARCHAR(64) NULL,
                    [delivery_status_code] SMALLINT NULL,
                    [delivery_status_text] NVARCHAR(128) NULL,
                    [retry_count] INT NOT NULL CONSTRAINT [DF_{validTable}_retry_count] DEFAULT (0),
                    [next_retry_at] DATETIME2(3) NULL,
                    [next_delivery_check_at] DATETIME2(3) NULL,
                    [locked_until] DATETIME2(3) NULL,
                    [worker_id] VARCHAR(64) NULL,
                    [sent_at] DATETIME2(3) NULL,
                    [delivered_at] DATETIME2(3) NULL,
                    [updated_at] DATETIME2(3) NULL,
                    [error_code] VARCHAR(64) NULL,
                    [error_message] NVARCHAR(500) NULL
                );
            END
            """;

        var pendingIdx = $"""
            IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'{objectNameLiteral}') AND name = N'IX_{validTable}_pending')
            BEGIN
                CREATE NONCLUSTERED INDEX [IX_{validTable}_pending]
                ON {qualified} ([state], [is_otp], [priority] DESC, [scheduled_at], [next_retry_at], [id])
                INCLUDE ([recipient_phone], [sender_number])
                WHERE [state] IN (0, 1);
            END
            """;

        var deliveryIdx = $"""
            IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'{objectNameLiteral}') AND name = N'IX_{validTable}_delivery')
            BEGIN
                CREATE NONCLUSTERED INDEX [IX_{validTable}_delivery]
                ON {qualified} ([next_delivery_check_at], [sent_at])
                INCLUDE ([niksms_message_id])
                WHERE [state] = 2;
            END
            """;

        return [createTable, pendingIdx, deliveryIdx];
    }

    public override DbaScriptBundle GenerateDbaScripts(string? schema, string tableName, string agentUsername = "niksms_agent")
    {
        var validUser = SqlIdentifierGuard.ValidateRequiredIdentifier(agentUsername, nameof(agentUsername));
        var validSchema = SqlIdentifierGuard.ValidateOptionalSchema(schema) ?? "dbo";
        var validTable = SqlIdentifierGuard.ValidateRequiredIdentifier(tableName, nameof(tableName));
        var qualified = $"{QuoteIdentifier(validSchema)}.{QuoteIdentifier(validTable)}";

        var ddl = string.Join("\nGO\n\n", GetCreateTableStatements(validSchema, validTable));
        var grant = $"""
            -- Create least-privilege SQL Server login & user for NikSms Connector
            CREATE LOGIN [{validUser}] WITH PASSWORD = N'REPLACE_WITH_STRONG_PASSWORD';
            GO
            CREATE USER [{validUser}] FOR LOGIN [{validUser}];
            GO
            -- Grant ONLY SELECT and UPDATE on the outbox table (no DROP, ALTER, DELETE, or access to other tables)
            GRANT SELECT, UPDATE ON OBJECT::{qualified} TO [{validUser}];
            GO
            """;

        return new DbaScriptBundle(Engine, qualified, ddl, grant);
    }

    public override string BuildSingleStatementClaimPendingSql(string qualifiedTable) =>
        $"""
        WITH cte AS (
            SELECT TOP (@batchSize) *
            FROM {qualifiedTable} WITH (UPDLOCK, READPAST, ROWLOCK)
            WHERE state = 0
              AND is_otp = @isOtp
              AND (scheduled_at IS NULL OR scheduled_at <= @nowUtc)
              AND (next_retry_at IS NULL OR next_retry_at <= @nowUtc)
            ORDER BY priority DESC, id ASC
        )
        UPDATE cte
        SET state = 1,
            locked_until = @lockedUntilUtc,
            worker_id = @workerId,
            updated_at = @nowUtc,
            niksms_message_id = CASE
                WHEN niksms_message_id IS NULL OR niksms_message_id = '' THEN LOWER(CAST(NEWID() AS VARCHAR(36)))
                ELSE niksms_message_id
            END
        OUTPUT {BuildInsertedColumns()};
        """;

    public override string BuildSingleStatementClaimExpiredSql(string qualifiedTable) =>
        $"""
        WITH cte AS (
            SELECT TOP (@batchSize) *
            FROM {qualifiedTable} WITH (UPDLOCK, READPAST, ROWLOCK)
            WHERE state = 1
              AND locked_until IS NOT NULL
              AND locked_until < @nowUtc
            ORDER BY locked_until ASC, id ASC
        )
        UPDATE cte
        SET locked_until = @lockedUntilUtc,
            worker_id = @workerId,
            niksms_message_id = CASE
                WHEN niksms_message_id IS NULL OR niksms_message_id = '' THEN LOWER(CAST(NEWID() AS VARCHAR(36)))
                ELSE niksms_message_id
            END
        OUTPUT {BuildInsertedColumns()};
        """;

    public override string BuildInsertTestMessageSql(string qualifiedTable) =>
        $"""
        INSERT INTO {qualifiedTable} (recipient_phone, message_text, sender_number, is_otp, client_ref_id, created_at, updated_at)
        VALUES (@recipientPhone, @messageText, @senderNumber, @isOtp, @clientRefId, @nowUtc, @nowUtc);
        SELECT CAST(SCOPE_IDENTITY() AS BIGINT);
        """;

    protected override string BuildLimitOnlyClause(string limitParam) =>
        $"OFFSET 0 ROWS FETCH NEXT {limitParam} ROWS ONLY";

    protected override string BuildPagedClause(string limitParam, string offsetParam) =>
        $"OFFSET {offsetParam} ROWS FETCH NEXT {limitParam} ROWS ONLY";

    private static string BuildInsertedColumns() => string.Join(", ",
        SelectColumns.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => "INSERTED." + line.TrimEnd(',')));
}
