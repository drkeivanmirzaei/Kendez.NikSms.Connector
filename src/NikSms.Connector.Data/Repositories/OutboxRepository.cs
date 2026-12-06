using System.Data;
using System.Data.Common;
using System.Diagnostics;
using Dapper;
using Microsoft.Data.Sqlite;
using NikSms.Connector.Core.Enums;
using NikSms.Connector.Core.Models;
using NikSms.Connector.Data.Abstractions;
using NikSms.Connector.Data.Models;
using NikSms.Connector.Data.Sql;

namespace NikSms.Connector.Data.Repositories;

/// <summary>
/// Engine-agnostic Dapper implementation of <see cref="IOutboxRepository"/> backed by <see cref="IDbDialect"/>.
/// </summary>
public sealed class OutboxRepository : IOutboxRepository
{
    private readonly IDbDialect _dialect;
    private readonly string _connectionString;
    private readonly string? _schemaName;
    private readonly string _tableName;
    private readonly string _qualifiedTable;

    public OutboxRepository(IDbDialect dialect, string connectionString, string? schemaName, string tableName)
    {
        _dialect = dialect ?? throw new ArgumentNullException(nameof(dialect));
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        _connectionString = connectionString;
        _schemaName = SqlIdentifierGuard.ValidateOptionalSchema(schemaName);
        _tableName = SqlIdentifierGuard.ValidateRequiredIdentifier(tableName, nameof(tableName));
        _qualifiedTable = _dialect.FormatTableName(_schemaName, _tableName);
    }

    public DbaScriptBundle GenerateDbaScripts(string agentUsername = "niksms_agent") =>
        _dialect.GenerateDbaScripts(_schemaName, _tableName, agentUsername);

    public SqlTransparencySnapshot GetSqlTransparency() =>
        new(_dialect.Engine, _qualifiedTable, _dialect.BuildTransparencyQueries(_qualifiedTable));

    public async Task<DbConnectionTestResult> TestConnectionAsync(CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            await using var conn = _dialect.CreateConnection(_connectionString);
            await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
            await conn.ExecuteScalarAsync<int>(
                new CommandDefinition(_dialect.BuildTestConnectionSql(), cancellationToken: cancellationToken)).ConfigureAwait(false);

            sw.Stop();
            return new DbConnectionTestResult(true, sw.ElapsedMilliseconds, TryGetServerVersion(conn), null);
        }
        catch (Exception ex)
        {
            sw.Stop();
            return new DbConnectionTestResult(false, sw.ElapsedMilliseconds, null, ex.Message);
        }
    }

    public async Task<PermissionCheckResult> VerifyTablePermissionsAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await using var conn = _dialect.CreateConnection(_connectionString);
            await conn.OpenAsync(cancellationToken).ConfigureAwait(false);

            try
            {
                await conn.ExecuteScalarAsync<int>(
                    new CommandDefinition(_dialect.BuildSelectPermissionCheckSql(_qualifiedTable), cancellationToken: cancellationToken))
                    .ConfigureAwait(false);
            }
            catch (Exception selectEx)
            {
                var tableExists = !LooksLikeMissingTableError(selectEx.Message);
                return new PermissionCheckResult(tableExists, false, false, selectEx.Message);
            }

            try
            {
                await conn.ExecuteAsync(
                    new CommandDefinition(_dialect.BuildUpdatePermissionCheckSql(_qualifiedTable), cancellationToken: cancellationToken))
                    .ConfigureAwait(false);
                return new PermissionCheckResult(true, true, true, null);
            }
            catch (Exception updateEx)
            {
                return new PermissionCheckResult(true, true, false, updateEx.Message);
            }
        }
        catch (Exception connEx)
        {
            return new PermissionCheckResult(false, false, false, connEx.Message);
        }
    }

    public async Task EnsureTableCreatedAsync(CancellationToken cancellationToken = default)
    {
        var statements = _dialect.GetCreateTableStatements(_schemaName, _tableName);
        await using var conn = _dialect.CreateConnection(_connectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);

        foreach (var statement in statements)
        {
            await conn.ExecuteAsync(new CommandDefinition(statement, cancellationToken: cancellationToken))
                .ConfigureAwait(false);
        }
    }

    public async Task<IReadOnlyList<OutboxMessage>> ClaimPendingAsync(
        bool isOtp,
        int batchSize,
        string workerId,
        int leaseSeconds,
        DateTime nowUtc,
        CancellationToken cancellationToken = default)
    {
        if (batchSize <= 0)
            return [];

        ArgumentException.ThrowIfNullOrWhiteSpace(workerId);
        var utcNow = EnsureUtc(nowUtc);
        var lockedUntilUtc = utcNow.AddSeconds(Math.Max(5, leaseSeconds));

        var parameters = new
        {
            isOtp = _dialect.ToDbBool(isOtp),
            batchSize,
            workerId,
            nowUtc = utcNow,
            lockedUntilUtc
        };

        if (_dialect.SupportsSingleStatementClaim)
        {
            await using var conn = _dialect.CreateConnection(_connectionString);
            await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
            var rows = await conn.QueryAsync<OutboxMessage>(
                new CommandDefinition(_dialect.BuildSingleStatementClaimPendingSql(_qualifiedTable), parameters, cancellationToken: cancellationToken))
                .ConfigureAwait(false);
            return [.. rows];
        }

        return await ClaimTransactionalAsync(
            _dialect.BuildSelectClaimIdsPendingSql(_qualifiedTable),
            parameters,
            workerId,
            lockedUntilUtc,
            utcNow,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<OutboxMessage>> ClaimExpiredProcessingAsync(
        int batchSize,
        string workerId,
        int leaseSeconds,
        DateTime nowUtc,
        CancellationToken cancellationToken = default)
    {
        if (batchSize <= 0)
            return [];

        ArgumentException.ThrowIfNullOrWhiteSpace(workerId);
        var utcNow = EnsureUtc(nowUtc);
        var lockedUntilUtc = utcNow.AddSeconds(Math.Max(5, leaseSeconds));

        var parameters = new
        {
            batchSize,
            workerId,
            nowUtc = utcNow,
            lockedUntilUtc
        };

        if (_dialect.SupportsSingleStatementClaim)
        {
            await using var conn = _dialect.CreateConnection(_connectionString);
            await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
            var rows = await conn.QueryAsync<OutboxMessage>(
                new CommandDefinition(_dialect.BuildSingleStatementClaimExpiredSql(_qualifiedTable), parameters, cancellationToken: cancellationToken))
                .ConfigureAwait(false);
            return [.. rows];
        }

        return await ClaimTransactionalAsync(
            _dialect.BuildSelectClaimIdsExpiredSql(_qualifiedTable),
            parameters,
            workerId,
            lockedUntilUtc,
            utcNow,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<OutboxMessage>> GetDueForDeliveryCheckAsync(
        int batchSize,
        DateTime nowUtc,
        CancellationToken cancellationToken = default)
    {
        if (batchSize <= 0)
            return [];

        var utcNow = EnsureUtc(nowUtc);
        var minSentAtUtc = utcNow.AddHours(-48);

        await using var conn = _dialect.CreateConnection(_connectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);

        var rows = await conn.QueryAsync<OutboxMessage>(
            new CommandDefinition(
                _dialect.BuildSelectDueForDeliverySql(_qualifiedTable),
                new { batchSize, nowUtc = utcNow, minSentAtUtc },
                cancellationToken: cancellationToken))
            .ConfigureAwait(false);

        return [.. rows];
    }

    public Task MarkSentAsync(IEnumerable<OutboxSentUpdate> updates, DateTime nowUtc, CancellationToken cancellationToken = default)
    {
        var utcNow = EnsureUtc(nowUtc);
        return ExecuteBatchInTransactionAsync(
            _dialect.BuildMarkSentSql(_qualifiedTable),
            updates.Select(u => (object)new
            {
                id = u.Id,
                nikSmsMessageId = u.NikSmsMessageId,
                nikSmsOperationId = u.NikSmsOperationId,
                sentAtUtc = EnsureUtc(u.SentAtUtc),
                nextDeliveryCheckAtUtc = EnsureUtc(u.NextDeliveryCheckAtUtc),
                nowUtc = utcNow
            }),
            cancellationToken);
    }

    public Task MarkRetryAsync(IEnumerable<OutboxRetryUpdate> updates, DateTime nowUtc, CancellationToken cancellationToken = default)
    {
        var utcNow = EnsureUtc(nowUtc);
        return ExecuteBatchInTransactionAsync(
            _dialect.BuildMarkRetrySql(_qualifiedTable),
            updates.Select(u => (object)new
            {
                id = u.Id,
                retryCount = u.RetryCount,
                nextRetryAtUtc = EnsureUtc(u.NextRetryAtUtc),
                errorCode = u.ErrorCode,
                errorMessage = u.ErrorMessage,
                nowUtc = utcNow
            }),
            cancellationToken);
    }

    public Task MarkFailedAsync(IEnumerable<OutboxFailedUpdate> updates, DateTime nowUtc, CancellationToken cancellationToken = default)
    {
        var utcNow = EnsureUtc(nowUtc);
        return ExecuteBatchInTransactionAsync(
            _dialect.BuildMarkFailedSql(_qualifiedTable),
            updates.Select(u => (object)new
            {
                id = u.Id,
                errorCode = u.ErrorCode,
                errorMessage = u.ErrorMessage,
                nowUtc = utcNow
            }),
            cancellationToken);
    }

    public Task MarkDeliveryUpdatesAsync(IEnumerable<OutboxDeliveryUpdate> updates, DateTime nowUtc, CancellationToken cancellationToken = default)
    {
        var utcNow = EnsureUtc(nowUtc);
        return ExecuteBatchInTransactionAsync(
            _dialect.BuildMarkDeliveryUpdateSql(_qualifiedTable),
            updates.Select(u => (object)new
            {
                id = u.Id,
                newState = (short)u.NewState,
                deliveryStatusCode = u.DeliveryStatusCode,
                deliveryStatusText = u.DeliveryStatusText,
                nextDeliveryCheckAtUtc = u.NextDeliveryCheckAtUtc.HasValue ? EnsureUtc(u.NextDeliveryCheckAtUtc.Value) : (DateTime?)null,
                deliveredAtUtc = u.DeliveredAtUtc.HasValue ? EnsureUtc(u.DeliveredAtUtc.Value) : (DateTime?)null,
                nowUtc = utcNow
            }),
            cancellationToken);
    }

    public async Task<OutboxQueueStats> GetQueueStatsAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = _dialect.CreateConnection(_connectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
        return await conn.QuerySingleAsync<OutboxQueueStats>(
            new CommandDefinition(_dialect.BuildGetQueueStatsSql(_qualifiedTable), cancellationToken: cancellationToken))
            .ConfigureAwait(false);
    }

    public async Task<OutboxPageResult> QueryMessagesAsync(OutboxQueryFilter filter, CancellationToken cancellationToken = default)
    {
        var page = Math.Max(1, filter.Page);
        var pageSize = Math.Clamp(filter.PageSize, 1, 200);
        var offset = (page - 1) * pageSize;

        var (countSql, pageSql) = _dialect.BuildQueryMessagesSql(_qualifiedTable, filter);

        var parameters = new
        {
            state = filter.State.HasValue ? (short)filter.State.Value : (short?)null,
            isOtp = filter.IsOtp.HasValue ? _dialect.ToDbBool(filter.IsOtp.Value) : null,
            searchPattern = string.IsNullOrWhiteSpace(filter.Search) ? null : $"%{filter.Search.Trim().ToLowerInvariant()}%",
            fromUtc = filter.FromUtc.HasValue ? EnsureUtc(filter.FromUtc.Value) : (DateTime?)null,
            toUtc = filter.ToUtc.HasValue ? EnsureUtc(filter.ToUtc.Value) : (DateTime?)null,
            limit = pageSize,
            offset
        };

        await using var conn = _dialect.CreateConnection(_connectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);

        var totalCount = await conn.ExecuteScalarAsync<long>(
            new CommandDefinition(countSql, parameters, cancellationToken: cancellationToken)).ConfigureAwait(false);

        var items = totalCount == 0
            ? []
            : (await conn.QueryAsync<OutboxMessage>(
                new CommandDefinition(pageSql, parameters, cancellationToken: cancellationToken)).ConfigureAwait(false)).ToList();

        return new OutboxPageResult(items, totalCount, page, pageSize);
    }

    public Task<int> RetryFailedAsync(IReadOnlyList<long>? ids, DateTime nowUtc, CancellationToken cancellationToken = default) =>
        BulkTransitionByIdsAsync(ids, byIds => _dialect.BuildRetryFailedSql(_qualifiedTable, byIds), nowUtc, cancellationToken);

    public Task<int> CancelPendingAsync(IReadOnlyList<long>? ids, DateTime nowUtc, CancellationToken cancellationToken = default) =>
        BulkTransitionByIdsAsync(ids, byIds => _dialect.BuildCancelPendingSql(_qualifiedTable, byIds), nowUtc, cancellationToken);

    public async Task<long> InsertTestMessageAsync(
        string recipientPhone,
        string messageText,
        string? senderNumber,
        bool isOtp,
        string? clientRefId,
        DateTime nowUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(recipientPhone);
        ArgumentException.ThrowIfNullOrWhiteSpace(messageText);

        var utcNow = EnsureUtc(nowUtc);
        var sql = _dialect.BuildInsertTestMessageSql(_qualifiedTable);

        await using var conn = _dialect.CreateConnection(_connectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);

        if (_dialect.Engine == DatabaseEngine.Oracle)
        {
            var dp = new DynamicParameters();
            dp.Add("recipientPhone", recipientPhone);
            dp.Add("messageText", messageText);
            dp.Add("senderNumber", senderNumber);
            dp.Add("isOtp", _dialect.ToDbBool(isOtp));
            dp.Add("clientRefId", clientRefId);
            dp.Add("nowUtc", utcNow);
            dp.Add("newId", dbType: DbType.Int64, direction: ParameterDirection.Output);

            await conn.ExecuteAsync(new CommandDefinition(sql, dp, cancellationToken: cancellationToken))
                .ConfigureAwait(false);
            return dp.Get<long>("newId");
        }

        return await conn.ExecuteScalarAsync<long>(
            new CommandDefinition(
                sql,
                new
                {
                    recipientPhone,
                    messageText,
                    senderNumber,
                    isOtp = _dialect.ToDbBool(isOtp),
                    clientRefId,
                    nowUtc = utcNow
                },
                cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<OutboxMessage>> ClaimTransactionalAsync(
        string selectIdsSql,
        object selectParams,
        string workerId,
        DateTime lockedUntilUtc,
        DateTime utcNow,
        CancellationToken cancellationToken)
    {
        await using var conn = _dialect.CreateConnection(_connectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);

        var preamble = _dialect.BuildBeginClaimTransactionSql();
        if (!string.IsNullOrEmpty(preamble))
        {
            await conn.ExecuteAsync(new CommandDefinition(preamble, cancellationToken: cancellationToken))
                .ConfigureAwait(false);
        }

        await using var tx = await BeginClaimTransactionAsync(conn, cancellationToken).ConfigureAwait(false);

        var ids = (await conn.QueryAsync<long>(
            new CommandDefinition(selectIdsSql, selectParams, tx, cancellationToken: cancellationToken))
            .ConfigureAwait(false)).ToArray();

        if (ids.Length == 0)
        {
            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
            return [];
        }

        await conn.ExecuteAsync(
            new CommandDefinition(
                _dialect.BuildUpdateClaimedIdsSql(_qualifiedTable),
                new { ids, workerId, lockedUntilUtc, nowUtc = utcNow },
                tx,
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        var rows = (await conn.QueryAsync<OutboxMessage>(
            new CommandDefinition(
                _dialect.BuildSelectByIdsSql(_qualifiedTable),
                new { ids },
                tx,
                cancellationToken: cancellationToken)).ConfigureAwait(false)).ToList();

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        return rows;
    }

    private static ValueTask<DbTransaction> BeginClaimTransactionAsync(DbConnection conn, CancellationToken cancellationToken)
    {
        if (conn is SqliteConnection sqliteConn)
            return ValueTask.FromResult<DbTransaction>(sqliteConn.BeginTransaction(deferred: false));

        return conn.BeginTransactionAsync(cancellationToken);
    }

    private async Task ExecuteBatchInTransactionAsync(
        string sql,
        IEnumerable<object> parameterRows,
        CancellationToken cancellationToken)
    {
        var items = parameterRows as IReadOnlyCollection<object> ?? parameterRows.ToList();
        if (items.Count == 0)
            return;

        await using var conn = _dialect.CreateConnection(_connectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);

        await using var tx = await BeginClaimTransactionAsync(conn, cancellationToken).ConfigureAwait(false);
        await conn.ExecuteAsync(new CommandDefinition(sql, items, tx, cancellationToken: cancellationToken))
            .ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<int> BulkTransitionByIdsAsync(
        IReadOnlyList<long>? ids,
        Func<bool, string> sqlBuilder,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        var utcNow = EnsureUtc(nowUtc);
        await using var conn = _dialect.CreateConnection(_connectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);

        if (ids is not { Count: > 0 })
        {
            return await conn.ExecuteAsync(
                new CommandDefinition(sqlBuilder(false), new { nowUtc = utcNow }, cancellationToken: cancellationToken))
                .ConfigureAwait(false);
        }

        var affected = 0;
        var sql = sqlBuilder(true);
        await using var tx = await BeginClaimTransactionAsync(conn, cancellationToken).ConfigureAwait(false);
        foreach (var chunk in ids.Chunk(500))
        {
            affected += await conn.ExecuteAsync(
                new CommandDefinition(sql, new { ids = chunk, nowUtc = utcNow }, tx, cancellationToken: cancellationToken))
                .ConfigureAwait(false);
        }

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        return affected;
    }

    private static DateTime EnsureUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };

    private static string? TryGetServerVersion(DbConnection conn)
    {
        try
        {
            return conn.ServerVersion;
        }
        catch
        {
            return null;
        }
    }

    private static bool LooksLikeMissingTableError(string message) =>
        message.Contains("no such table", StringComparison.OrdinalIgnoreCase)
        || message.Contains("Invalid object name", StringComparison.OrdinalIgnoreCase)
        || message.Contains("does not exist", StringComparison.OrdinalIgnoreCase)
        || message.Contains("doesn't exist", StringComparison.OrdinalIgnoreCase)
        || message.Contains("ORA-00942", StringComparison.OrdinalIgnoreCase);
}
