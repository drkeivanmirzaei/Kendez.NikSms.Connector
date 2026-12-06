using System.Collections.Concurrent;
using Dapper;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using NikSms.Connector.Core.Enums;
using NikSms.Connector.Core.Models;
using NikSms.Connector.Data.Dialects;
using NikSms.Connector.Data.Models;
using NikSms.Connector.Data.Repositories;
using NikSms.Connector.Host.Workers.Orchestration;
using NikSms.Connector.Host.Workers.Processors;
using NikSms.Connector.NikSmsClient.Abstractions;
using NikSms.Connector.NikSmsClient.Models;
using NikSms.Connector.NikSmsClient.Resilience;

namespace NikSms.Connector.Tests;

public sealed class ConcurrencyAndLoadTests : IDisposable
{
    private sealed class AdjustableClock(DateTimeOffset startUtc) : TimeProvider
    {
        private DateTimeOffset _now = startUtc;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan delta) => _now = _now.Add(delta);
    }

    private sealed class ConcurrentFakeNikSmsApiClient : INikSmsApiClient
    {
        private int _singleCalls;
        private int _otpCalls;
        private int _groupCalls;
        private int _ptpCalls;
        private int _statusCalls;

        public int SingleCalls => Volatile.Read(ref _singleCalls);
        public int OtpCalls => Volatile.Read(ref _otpCalls);
        public int GroupCalls => Volatile.Read(ref _groupCalls);
        public int PtpCalls => Volatile.Read(ref _ptpCalls);
        public int StatusCalls => Volatile.Read(ref _statusCalls);

        public ConcurrentBag<string> SentMessageIds { get; } = [];
        public ConcurrentDictionary<string, byte> StatusByMessageId { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Task<NikSmsApiResult<NikSmsSendResult>> SendSingleAsync(
            string baseUrl,
            SingleSendRequest request,
            CancellationToken ct = default)
        {
            Interlocked.Increment(ref _singleCalls);
            if (!string.IsNullOrWhiteSpace(request.MessageId))
                SentMessageIds.Add(request.MessageId);

            return Task.FromResult(SuccessResult("op-single"));
        }

        public Task<NikSmsApiResult<NikSmsSendResult>> SendOtpAsync(
            string baseUrl,
            SingleSendRequest request,
            CancellationToken ct = default)
        {
            Interlocked.Increment(ref _otpCalls);
            if (!string.IsNullOrWhiteSpace(request.MessageId))
                SentMessageIds.Add(request.MessageId);

            return Task.FromResult(SuccessResult("op-otp"));
        }

        public Task<NikSmsApiResult<NikSmsSendResult>> SendGroupAsync(
            string baseUrl,
            GroupSendRequest request,
            CancellationToken ct = default)
        {
            Interlocked.Increment(ref _groupCalls);
            foreach (var r in request.Recipients)
            {
                if (!string.IsNullOrWhiteSpace(r.MessageId))
                    SentMessageIds.Add(r.MessageId);
            }

            return Task.FromResult(SuccessResult("op-group"));
        }

        public Task<NikSmsApiResult<NikSmsSendResult>> SendPtpAsync(
            string baseUrl,
            PtpSendRequest request,
            CancellationToken ct = default)
        {
            Interlocked.Increment(ref _ptpCalls);
            foreach (var r in request.Recipients)
            {
                if (!string.IsNullOrWhiteSpace(r.MessageId))
                    SentMessageIds.Add(r.MessageId);
            }

            return Task.FromResult(SuccessResult("op-ptp"));
        }

        public Task<NikSmsApiResult<IReadOnlyList<NikSmsStatusItem>>> GetSmsStatusAsync(
            string baseUrl,
            SmsStatusBatchRequest request,
            CancellationToken ct = default)
        {
            Interlocked.Increment(ref _statusCalls);
            IReadOnlyList<NikSmsStatusItem> items = request.MessageIds
                .Where(id => StatusByMessageId.ContainsKey(id))
                .Select(id => new NikSmsStatusItem(id, StatusByMessageId[id]))
                .ToList();

            return Task.FromResult(new NikSmsApiResult<IReadOnlyList<NikSmsStatusItem>>
            {
                Outcome = NikSmsOutcomeKind.Success,
                HttpStatusCode = 200,
                Data = items
            });
        }

        public Task<NikSmsApiResult<NikSmsCreditInfo>> GetCreditAsync(string baseUrl, string apiKey, CancellationToken ct = default) =>
            Task.FromResult(new NikSmsApiResult<NikSmsCreditInfo>
            {
                Outcome = NikSmsOutcomeKind.Success,
                HttpStatusCode = 200,
                Data = new NikSmsCreditInfo(500_000m, 1)
            });

        public Task<NikSmsApiResult<NikSmsExpireDateInfo>> GetPanelExpireDateAsync(string baseUrl, string apiKey, CancellationToken ct = default) =>
            Task.FromResult(new NikSmsApiResult<NikSmsExpireDateInfo>
            {
                Outcome = NikSmsOutcomeKind.Success,
                HttpStatusCode = 200,
                Data = new NikSmsExpireDateInfo(DateTime.UtcNow.AddYears(1))
            });

        private static NikSmsApiResult<NikSmsSendResult> SuccessResult(string operationId) => new()
        {
            Outcome = NikSmsOutcomeKind.Success,
            HttpStatusCode = 200,
            Data = new NikSmsSendResult(NikSmsMessageStatus.Successful, string.Empty, operationId, [])
        };
    }

    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"niksms-load-{Guid.NewGuid():N}");
    private readonly string _dbPath;
    private readonly string _connString;
    private readonly AdjustableClock _clock = new(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));
    private readonly OutboxRepository _repo;
    private readonly RuntimeContextSnapshot _ctx;

    public ConcurrencyAndLoadTests()
    {
        Directory.CreateDirectory(_tempDir);
        _dbPath = Path.Combine(_tempDir, "load_outbox.db");
        _connString = $"Data Source={_dbPath};Mode=ReadWriteCreate;Pooling=True";
        _repo = new OutboxRepository(new DbDialectFactory().Resolve(DatabaseEngine.Sqlite), _connString, null, "niksms_outbox");
        _repo.EnsureTableCreatedAsync().GetAwaiter().GetResult();

        using var conn = new SqliteConnection(_connString);
        conn.Open();
        conn.Execute("PRAGMA journal_mode = WAL; PRAGMA busy_timeout = 5000;");

        var config = new ConnectorConfig
        {
            IsSetupCompleted = true,
            UiLanguage = "fa",
            NikSms = new NikSmsSettings { ApiBaseUrl = "https://webservice.niksms.com" },
            Database = new DatabaseSettings { Engine = DatabaseEngine.Sqlite, TableName = "niksms_outbox" },
            Workers = new WorkerSettings
            {
                GroupBatchSize = 25,
                PtpBatchSize = 20,
                StatusBatchSize = 50,
                DeliveryInitialDelaySeconds = 20
            }
        };
        _ctx = new RuntimeContextSnapshot(config, "api-key-load-test", _repo);
    }

    [Fact]
    public async Task ParallelWorkers_UnderLoad_ProcessAllMessagesWithZeroDuplicates()
    {
        const int otpCount = 50;
        const int groupCount = 120;
        const int ptpCount = 120;
        const int invalidCount = 10;

        var now = _clock.GetUtcNow().UtcDateTime;
        await using (var conn = new SqliteConnection(_connString))
        {
            await conn.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();

            var rows = new List<object>(otpCount + groupCount + ptpCount + invalidCount);
            for (var i = 0; i < otpCount; i++)
                rows.Add(new { phone = $"0912000{i:D4}", text = $"کد تایید شما: {1000 + i}", isOtp = 1, refId = $"otp-{i}" });

            for (var i = 0; i < groupCount; i++)
                rows.Add(new { phone = $"0913000{i:D4}", text = "پیامک اطلاع‌رسانی گروهی", isOtp = 0, refId = $"grp-{i}" });

            for (var i = 0; i < ptpCount; i++)
                rows.Add(new { phone = $"0914000{i:D4}", text = $"پیام اختصاصی شماره {i}", isOtp = 0, refId = $"ptp-{i}" });

            for (var i = 0; i < invalidCount; i++)
                rows.Add(new { phone = $"021111{i:D4}", text = "شماره نامعتبر", isOtp = 0, refId = $"bad-{i}" });

            await conn.ExecuteAsync("""
                INSERT INTO "niksms_outbox" (recipient_phone, message_text, is_otp, client_ref_id, created_at)
                VALUES (@phone, @text, @isOtp, @refId, @now);
                """, rows.Select(r =>
                {
                    dynamic d = r;
                    return new { phone = (string)d.phone, text = (string)d.text, isOtp = (int)d.isOtp, refId = (string)d.refId, now };
                }), tx);

            await tx.CommitAsync();
        }

        var api = new ConcurrentFakeNikSmsApiClient();
        var breaker = new AccountCircuitBreaker(_clock);
        var orchestrator = new WorkerOrchestrator();
        var metrics = new RuntimeMetricsTracker(_clock);

        var otpProcessor = new OtpSendProcessor(api, breaker, orchestrator, metrics, NullLogger<OtpSendProcessor>.Instance, _clock);
        var bulkProcessor = new BulkSendProcessor(api, breaker, orchestrator, metrics, NullLogger<BulkSendProcessor>.Instance, _clock);

        async Task RunOtpWorkerAsync(string workerId)
        {
            while (true)
            {
                var processed = await otpProcessor.ProcessOnceAsync(_ctx, workerId);
                if (processed == 0)
                    break;
            }
        }

        async Task RunBulkWorkerAsync(string workerId)
        {
            while (true)
            {
                var processed = await bulkProcessor.ProcessOnceAsync(_ctx, workerId);
                if (processed == 0)
                    break;
            }
        }

        var tasks = new List<Task>
        {
            Task.Run(() => RunOtpWorkerAsync("otp-w1")),
            Task.Run(() => RunOtpWorkerAsync("otp-w2")),
            Task.Run(() => RunBulkWorkerAsync("bulk-w1")),
            Task.Run(() => RunBulkWorkerAsync("bulk-w2")),
            Task.Run(() => RunBulkWorkerAsync("bulk-w3"))
        };
        await Task.WhenAll(tasks);

        const int expectedValid = otpCount + groupCount + ptpCount;
        Assert.Equal(expectedValid, api.SentMessageIds.Count);
        Assert.Equal(expectedValid, api.SentMessageIds.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(otpCount, api.OtpCalls);
        Assert.True(api.GroupCalls > 0);
        Assert.True(api.PtpCalls > 0);
        Assert.Equal(0, api.SingleCalls);

        var stats = await _repo.GetQueueStatsAsync();
        Assert.Equal(expectedValid, stats.Sent);
        Assert.Equal(invalidCount, stats.Failed);
        Assert.Equal(0, stats.PendingOtp);
        Assert.Equal(0, stats.PendingBulk);
        Assert.Equal(0, stats.Processing);
    }

    [Fact]
    public async Task OtpLane_RemainsIsolated_WhenBulkBacklogIsLarge()
    {
        const int bulkBacklog = 200;
        const int otpCount = 25;
        var now = _clock.GetUtcNow().UtcDateTime;

        await using (var conn = new SqliteConnection(_connString))
        {
            await conn.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();

            for (var i = 0; i < bulkBacklog; i++)
            {
                await conn.ExecuteAsync("""
                    INSERT INTO "niksms_outbox" (recipient_phone, message_text, is_otp, client_ref_id, created_at)
                    VALUES (@phone, 'تبلیغاتی', 0, @refId, @now);
                    """, new { phone = $"0915000{i:D4}", refId = $"blk-{i}", now }, tx);
            }

            for (var i = 0; i < otpCount; i++)
            {
                await conn.ExecuteAsync("""
                    INSERT INTO "niksms_outbox" (recipient_phone, message_text, is_otp, client_ref_id, created_at)
                    VALUES (@phone, @text, 1, @refId, @now);
                    """, new { phone = $"0916000{i:D4}", text = $"OTP: {i}", refId = $"otp-{i}", now }, tx);
            }

            await tx.CommitAsync();
        }

        var api = new ConcurrentFakeNikSmsApiClient();
        var breaker = new AccountCircuitBreaker(_clock);
        var orchestrator = new WorkerOrchestrator();
        var metrics = new RuntimeMetricsTracker(_clock);
        var otpProcessor = new OtpSendProcessor(api, breaker, orchestrator, metrics, NullLogger<OtpSendProcessor>.Instance, _clock);

        while (await otpProcessor.ProcessOnceAsync(_ctx, "otp-solo") > 0)
        {
        }

        var stats = await _repo.GetQueueStatsAsync();
        Assert.Equal(otpCount, stats.Sent);
        Assert.Equal(0, stats.PendingOtp);
        Assert.Equal(bulkBacklog, stats.PendingBulk);
        Assert.Equal(otpCount, api.OtpCalls);
        Assert.Equal(0, api.GroupCalls + api.PtpCalls + api.SingleCalls);
    }

    [Fact]
    public async Task HighVolumeDeliverySync_TransitionsMixedTerminalAndInQueueRows()
    {
        const int totalSent = 200;
        var t0 = _clock.GetUtcNow().UtcDateTime;

        await using (var conn = new SqliteConnection(_connString))
        {
            await conn.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();

            for (var i = 0; i < totalSent; i++)
            {
                await conn.ExecuteAsync("""
                    INSERT INTO "niksms_outbox" (recipient_phone, message_text, is_otp, client_ref_id, created_at)
                    VALUES (@phone, 'دلیوری انبوه', 0, @refId, @now);
                    """, new { phone = $"0917000{i:D4}", refId = $"deliv-{i}", now = t0 }, tx);
            }

            await tx.CommitAsync();
        }

        var claimed = await _repo.ClaimPendingAsync(false, totalSent, "seed-worker", 60, t0);
        Assert.Equal(totalSent, claimed.Count);

        var dueAt = t0.AddSeconds(20);
        var sentUpdates = claimed
            .Select(m => new OutboxSentUpdate(m.Id, m.NikSmsMessageId!, "op-seed", t0, dueAt))
            .ToArray();
        await _repo.MarkSentAsync(sentUpdates, t0);

        var api = new ConcurrentFakeNikSmsApiClient();
        for (var i = 0; i < claimed.Count; i++)
        {
            var msgId = claimed[i].NikSmsMessageId!;
            api.StatusByMessageId[msgId] = i switch
            {
                < 100 => (byte)NikSmsDeliveryStatus.Sent,
                < 150 => (byte)NikSmsDeliveryStatus.NotDeliverdBlackList,
                _ => (byte)NikSmsDeliveryStatus.InQueue
            };
        }

        var checkTime = t0.AddSeconds(30);
        _clock.Advance(TimeSpan.FromSeconds(30));

        var orchestrator = new WorkerOrchestrator();
        var metrics = new RuntimeMetricsTracker(_clock);
        var delivery = new DeliverySyncProcessor(api, orchestrator, metrics, _clock);

        var totalProcessed = 0;
        while (true)
        {
            var batch = await delivery.ProcessOnceAsync(_ctx);
            if (batch == 0)
                break;
            totalProcessed += batch;
        }

        Assert.Equal(totalSent, totalProcessed);
        Assert.Equal(4, api.StatusCalls); // 200 rows / StatusBatchSize(50)

        var stats = await _repo.GetQueueStatsAsync();
        Assert.Equal(100, stats.Delivered);
        Assert.Equal(50, stats.Undelivered);
        Assert.Equal(50, stats.Sent);

        var stillSent = await _repo.QueryMessagesAsync(new OutboxQueryFilter(State: OutboxState.Sent, Page: 1, PageSize: 100));
        Assert.Equal(50, stillSent.TotalCount);
        Assert.All(stillSent.Items, row =>
        {
            Assert.Equal((short)NikSmsDeliveryStatus.InQueue, row.DeliveryStatusCode);
            Assert.NotNull(row.NextDeliveryCheckAt);
            Assert.True(row.NextDeliveryCheckAt!.Value > checkTime);
        });
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }
}
