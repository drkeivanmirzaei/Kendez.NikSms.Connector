using Dapper;
using Microsoft.Data.Sqlite;
using NikSms.Connector.Core.Enums;
using NikSms.Connector.Data.Dialects;
using NikSms.Connector.Data.Models;
using NikSms.Connector.Data.Repositories;

namespace NikSms.Connector.Tests;

public sealed class SqliteOutboxRepositoryTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"niksms-test-{Guid.NewGuid():N}.db");
    private readonly OutboxRepository _repo;

    public SqliteOutboxRepositoryTests()
    {
        var connString = $"Data Source={_dbPath};Mode=ReadWriteCreate";
        _repo = new OutboxRepository(new DbDialectFactory().Resolve(DatabaseEngine.Sqlite), connString, null, "niksms_outbox");
    }

    [Fact]
    public async Task ConnectionPermissionAndSchemaSetup_WorkEndToEnd()
    {
        var connTest = await _repo.TestConnectionAsync();
        Assert.True(connTest.Success);

        var beforeCreate = await _repo.VerifyTablePermissionsAsync();
        Assert.False(beforeCreate.TableExists);
        Assert.False(beforeCreate.IsReadyForRuntime);

        await _repo.EnsureTableCreatedAsync();
        // Idempotent second call should not fail
        await _repo.EnsureTableCreatedAsync();

        var afterCreate = await _repo.VerifyTablePermissionsAsync();
        Assert.True(afterCreate.TableExists);
        Assert.True(afterCreate.CanSelect);
        Assert.True(afterCreate.CanUpdate);
        Assert.True(afterCreate.IsReadyForRuntime);
    }

    [Fact]
    public async Task ClaimPending_SeparatesOtpAndBulk_RespectsScheduleAndGeneratesGuidIdempotently()
    {
        await _repo.EnsureTableCreatedAsync();
        var t0 = new DateTime(2026, 11, 30, 10, 0, 0, DateTimeKind.Utc);

        var otpId = await _repo.InsertTestMessageAsync("09120000001", "کد تایید: 1234", null, true, "otp-1", t0);
        var bulkLowId = await _repo.InsertTestMessageAsync("09120000002", "متن عادی", null, false, "blk-low", t0);

        // Insert a higher-priority bulk row and a future-scheduled bulk row via raw SQL
        await using (var conn = new SqliteConnection($"Data Source={_dbPath}"))
        {
            await conn.OpenAsync();
            await conn.ExecuteAsync("""
                INSERT INTO "niksms_outbox" (recipient_phone, message_text, is_otp, priority, scheduled_at, client_ref_id, created_at)
                VALUES
                    ('09120000003', 'فوری گروهی', 0, 10, NULL, 'blk-high', @now),
                    ('09120000004', 'آینده', 0, 99, @future, 'blk-future', @now);
                """, new { now = t0, future = t0.AddMinutes(30) });
        }

        // OTP lane only claims OTP row
        var otpClaimed = await _repo.ClaimPendingAsync(isOtp: true, batchSize: 10, "worker-otp", 60, t0);
        Assert.Single(otpClaimed);
        Assert.Equal(otpId, otpClaimed[0].Id);
        Assert.True(otpClaimed[0].IsOtp);
        Assert.Equal(OutboxState.Processing, otpClaimed[0].State);
        Assert.False(string.IsNullOrWhiteSpace(otpClaimed[0].NikSmsMessageId));

        // Bulk lane claims priority=10 first, then priority=0, and skips future-scheduled row
        var bulkClaimed = await _repo.ClaimPendingAsync(isOtp: false, batchSize: 10, "worker-bulk", 60, t0);
        Assert.Equal(2, bulkClaimed.Count);
        Assert.Equal("blk-high", bulkClaimed[0].ClientRefId);
        Assert.Equal(bulkLowId, bulkClaimed[1].Id);

        // Double claim yields empty
        Assert.Empty(await _repo.ClaimPendingAsync(isOtp: false, batchSize: 10, "worker-bulk", 60, t0));

        // Advancing time past schedule makes future row claimable
        var futureClaimed = await _repo.ClaimPendingAsync(isOtp: false, batchSize: 10, "worker-bulk", 60, t0.AddMinutes(31));
        Assert.Single(futureClaimed);
        Assert.Equal("blk-future", futureClaimed[0].ClientRefId);
    }

    [Fact]
    public async Task LeaseRecoveryAndDeliveryLifecycle_PreserveMessageIdAndUpdateStates()
    {
        await _repo.EnsureTableCreatedAsync();
        var t0 = new DateTime(2026, 11, 30, 10, 0, 0, DateTimeKind.Utc);

        await _repo.InsertTestMessageAsync("09121112233", "تست بازیابی", "50004001", false, "inv-42", t0);
        var initialClaim = await _repo.ClaimPendingAsync(isOtp: false, 5, "w1", leaseSeconds: 30, t0);
        var originalGuid = initialClaim[0].NikSmsMessageId;
        Assert.False(string.IsNullOrWhiteSpace(originalGuid));

        // Before lease expires -> nothing recovered
        Assert.Empty(await _repo.ClaimExpiredProcessingAsync(5, "recovery", 60, t0.AddSeconds(20)));

        // After lease expires -> recovered WITH THE SAME NikSmsMessageId
        var recovered = await _repo.ClaimExpiredProcessingAsync(5, "recovery", 60, t0.AddSeconds(35));
        Assert.Single(recovered);
        Assert.Equal(originalGuid, recovered[0].NikSmsMessageId);
        Assert.Equal("recovery", recovered[0].WorkerId);

        // Mark Sent -> schedules delivery check in +20s
        await _repo.MarkSentAsync(
            [new OutboxSentUpdate(recovered[0].Id, originalGuid!, "op-77", t0.AddSeconds(36), t0.AddSeconds(56))],
            t0.AddSeconds(36));

        Assert.Empty(await _repo.GetDueForDeliveryCheckAsync(50, t0.AddSeconds(50)));
        var due = await _repo.GetDueForDeliveryCheckAsync(50, t0.AddSeconds(60));
        Assert.Single(due);

        // Mark Delivered
        await _repo.MarkDeliveryUpdatesAsync(
            [new OutboxDeliveryUpdate(due[0].Id, OutboxState.Delivered, 3, "ارسال و تحویل شد", null, t0.AddSeconds(61))],
            t0.AddSeconds(61));

        var stats = await _repo.GetQueueStatsAsync();
        Assert.Equal(1, stats.Delivered);
        Assert.Equal(0, stats.TotalPending);
    }

    [Fact]
    public async Task RetryCancelAndQuery_WorkAcrossStatesAndFilters()
    {
        await _repo.EnsureTableCreatedAsync();
        var t0 = new DateTime(2026, 11, 30, 10, 0, 0, DateTimeKind.Utc);

        var id1 = await _repo.InsertTestMessageAsync("09120001111", "msg 1", null, false, "ord-100", t0);
        var id2 = await _repo.InsertTestMessageAsync("09120002222", "msg 2", null, true, "otp-200", t0);

        await _repo.MarkFailedAsync([new OutboxFailedUpdate(id1, "INVALID_PHONE", "Bad number")], t0);
        Assert.Equal(1, await _repo.CancelPendingAsync([id2], t0));

        var page = await _repo.QueryMessagesAsync(new OutboxQueryFilter(Search: "ord-100"));
        Assert.Equal(1, page.TotalCount);
        Assert.Equal(OutboxState.Failed, page.Items[0].State);

        Assert.Equal(1, await _repo.RetryFailedAsync([id1], t0.AddSeconds(1)));
        var stats = await _repo.GetQueueStatsAsync();
        Assert.Equal(1, stats.PendingBulk);
        Assert.Equal(1, stats.Canceled);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (File.Exists(_dbPath))
            File.Delete(_dbPath);
    }
}
