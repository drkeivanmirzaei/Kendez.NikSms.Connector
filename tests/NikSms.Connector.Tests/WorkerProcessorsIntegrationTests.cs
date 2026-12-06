using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using NikSms.Connector.Core.Configuration;
using NikSms.Connector.Core.Enums;
using NikSms.Connector.Core.Models;
using NikSms.Connector.Core.Security;
using NikSms.Connector.Data.Dialects;
using NikSms.Connector.Data.Repositories;
using NikSms.Connector.Host.Workers.Orchestration;
using NikSms.Connector.Host.Workers.Processors;
using NikSms.Connector.NikSmsClient.Abstractions;
using NikSms.Connector.NikSmsClient.Models;
using NikSms.Connector.NikSmsClient.RateLimiting;
using NikSms.Connector.NikSmsClient.Resilience;

namespace NikSms.Connector.Tests;

public sealed class WorkerProcessorsIntegrationTests : IDisposable
{
    private sealed class AdjustableClock(DateTimeOffset startUtc) : TimeProvider
    {
        private DateTimeOffset _now = startUtc;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Set(DateTimeOffset value) => _now = value;
        public void Advance(TimeSpan delta) => _now = _now.Add(delta);
    }

    private sealed class FakeNikSmsApiClient : INikSmsApiClient
    {
        public int SingleCalls { get; private set; }
        public int OtpCalls { get; private set; }
        public int GroupCalls { get; private set; }
        public int PtpCalls { get; private set; }

        public Func<NikSmsApiResult<NikSmsSendResult>> NextSendOutcome { get; set; } = () =>
            new NikSmsApiResult<NikSmsSendResult>
            {
                Outcome = NikSmsOutcomeKind.Success,
                HttpStatusCode = 200,
                Data = new NikSmsSendResult(NikSmsMessageStatus.Successful, "", "op-1", [])
            };

        public List<NikSmsStatusItem> StatusItems { get; } = [];
        public decimal CreditBalance { get; set; } = 100_000m;

        public Task<NikSmsApiResult<NikSmsSendResult>> SendSingleAsync(string baseUrl, SingleSendRequest request, CancellationToken ct = default)
        {
            SingleCalls++;
            return Task.FromResult(NextSendOutcome());
        }

        public Task<NikSmsApiResult<NikSmsSendResult>> SendOtpAsync(string baseUrl, SingleSendRequest request, CancellationToken ct = default)
        {
            OtpCalls++;
            return Task.FromResult(NextSendOutcome());
        }

        public Task<NikSmsApiResult<NikSmsSendResult>> SendGroupAsync(string baseUrl, GroupSendRequest request, CancellationToken ct = default)
        {
            GroupCalls++;
            return Task.FromResult(NextSendOutcome());
        }

        public Task<NikSmsApiResult<NikSmsSendResult>> SendPtpAsync(string baseUrl, PtpSendRequest request, CancellationToken ct = default)
        {
            PtpCalls++;
            return Task.FromResult(NextSendOutcome());
        }

        public Task<NikSmsApiResult<IReadOnlyList<NikSmsStatusItem>>> GetSmsStatusAsync(string baseUrl, SmsStatusBatchRequest request, CancellationToken ct = default)
        {
            IReadOnlyList<NikSmsStatusItem> matched = StatusItems
                .Where(s => request.MessageIds.Contains(s.MessageId, StringComparer.OrdinalIgnoreCase))
                .ToList();
            return Task.FromResult(new NikSmsApiResult<IReadOnlyList<NikSmsStatusItem>>
            {
                Outcome = NikSmsOutcomeKind.Success,
                HttpStatusCode = 200,
                Data = matched
            });
        }

        public Task<NikSmsApiResult<NikSmsCreditInfo>> GetCreditAsync(string baseUrl, string apiKey, CancellationToken ct = default) =>
            Task.FromResult(new NikSmsApiResult<NikSmsCreditInfo>
            {
                Outcome = NikSmsOutcomeKind.Success,
                HttpStatusCode = 200,
                Data = new NikSmsCreditInfo(CreditBalance, 1)
            });

        public Task<NikSmsApiResult<NikSmsExpireDateInfo>> GetPanelExpireDateAsync(string baseUrl, string apiKey, CancellationToken ct = default) =>
            Task.FromResult(new NikSmsApiResult<NikSmsExpireDateInfo>
            {
                Outcome = NikSmsOutcomeKind.Success,
                HttpStatusCode = 200,
                Data = new NikSmsExpireDateInfo(DateTime.UtcNow.AddYears(1))
            });
    }

    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"niksms-wkr-{Guid.NewGuid():N}");
    private readonly string _dbPath;
    private readonly AdjustableClock _clock = new(new DateTimeOffset(2026, 11, 30, 10, 0, 0, TimeSpan.Zero));
    private readonly OutboxRepository _repo;
    private readonly RuntimeContextSnapshot _ctx;

    public WorkerProcessorsIntegrationTests()
    {
        Directory.CreateDirectory(_tempDir);
        _dbPath = Path.Combine(_tempDir, "outbox.db");
        var connString = $"Data Source={_dbPath};Mode=ReadWriteCreate";
        _repo = new OutboxRepository(new DbDialectFactory().Resolve(DatabaseEngine.Sqlite), connString, null, "niksms_outbox");
        _repo.EnsureTableCreatedAsync().GetAwaiter().GetResult();

        var config = new ConnectorConfig
        {
            IsSetupCompleted = true,
            UiLanguage = "fa",
            NikSms = new NikSmsSettings { ApiBaseUrl = "https://webservice.niksms.com" },
            Database = new DatabaseSettings { Engine = DatabaseEngine.Sqlite, TableName = "niksms_outbox" },
            Workers = new WorkerSettings { DeliveryInitialDelaySeconds = 20 }
        };
        _ctx = new RuntimeContextSnapshot(config, "api-key-test", _repo);
    }

    [Fact]
    public async Task OtpAndBulkProcessors_CoalesceDeliverAndHandleCreditAutoPause()
    {
        var api = new FakeNikSmsApiClient();
        var breaker = new AccountCircuitBreaker(_clock);
        var orchestrator = new WorkerOrchestrator();
        var metrics = new RuntimeMetricsTracker(_clock);

        var otp = new OtpSendProcessor(api, breaker, orchestrator, metrics, NullLogger<OtpSendProcessor>.Instance, _clock);
        var bulk = new BulkSendProcessor(api, breaker, orchestrator, metrics, NullLogger<BulkSendProcessor>.Instance, _clock);

        var now = _clock.GetUtcNow().UtcDateTime;
        await _repo.InsertTestMessageAsync("0211111111", "bad phone", null, false, "bad", now);
        await _repo.InsertTestMessageAsync("09120000001", "کد: 1111", null, true, "otp1", now);
        await _repo.InsertTestMessageAsync("09120000002", "گروهی", null, false, "g1", now);
        await _repo.InsertTestMessageAsync("09120000003", "گروهی", null, false, "g2", now);
        await _repo.InsertTestMessageAsync("09120000004", "متن اول", null, false, "p1", now);
        await _repo.InsertTestMessageAsync("09120000005", "متن دوم", null, false, "p2", now);

        await otp.ProcessOnceAsync(_ctx, "w1");
        await bulk.ProcessOnceAsync(_ctx, "w1");

        Assert.Equal(1, api.OtpCalls);
        Assert.Equal(1, api.GroupCalls);
        Assert.Equal(1, api.PtpCalls);
        Assert.Equal(0, api.SingleCalls);

        var stats = await _repo.GetQueueStatsAsync();
        Assert.Equal(5, stats.Sent);
        Assert.Equal(1, stats.Failed);

        // Next bulk message hits CreditBlocked -> breaker trips & auto-pauses Bulk & Otp, requeues without retry penalty
        api.NextSendOutcome = () => new NikSmsApiResult<NikSmsSendResult>
        {
            Outcome = NikSmsOutcomeKind.AccountBlocked,
            HttpStatusCode = 401,
            BlockType = NikSmsBlockType.CreditBlocked,
            ErrorMessage = "Credit low"
        };
        await _repo.InsertTestMessageAsync("09120000006", "بعدی", null, false, "c1", now);
        await bulk.ProcessOnceAsync(_ctx, "w1");

        Assert.True(breaker.GetState().IsOpen);
        Assert.Equal(WorkerRunState.AutoPaused, orchestrator.GetLaneState(WorkerLane.Bulk));
        Assert.Equal(WorkerRunState.AutoPaused, orchestrator.GetLaneState(WorkerLane.Otp));

        var afterBlockStats = await _repo.GetQueueStatsAsync();
        Assert.Equal(1, afterBlockStats.PendingBulk);
    }

    [Fact]
    public async Task LeaseRecoveryAndDeliverySync_ConfirmCrashWithoutResend_UpdateDelivery_AndAutoRecoverCredit()
    {
        var api = new FakeNikSmsApiClient { CreditBalance = 0m };
        var breaker = new AccountCircuitBreaker(_clock);
        var orchestrator = new WorkerOrchestrator();
        var metrics = new RuntimeMetricsTracker(_clock);

        var recovery = new LeaseRecoveryProcessor(api, breaker, orchestrator, metrics, NullLogger<LeaseRecoveryProcessor>.Instance, _clock);
        var delivery = new DeliverySyncProcessor(api, orchestrator, metrics, _clock);

        var t0 = _clock.GetUtcNow().UtcDateTime;
        var confirmedId = await _repo.InsertTestMessageAsync("09121111111", "قبل از کرش ثبت شده", null, false, "crash-ok", t0);
        var lostId = await _repo.InsertTestMessageAsync("09122222222", "قبل از ارسال قطع شده", null, false, "crash-lost", t0);

        var claimed = await _repo.ClaimPendingAsync(false, 10, "dead-worker", 30, t0);
        var confirmedGuid = claimed.Single(x => x.Id == confirmedId).NikSmsMessageId!;
        var lostGuid = claimed.Single(x => x.Id == lostId).NikSmsMessageId!;

        // Simulate NikSms already accepted confirmedGuid, while lostGuid is NotFound
        api.StatusItems.Add(new NikSmsStatusItem(confirmedGuid, (byte)NikSmsDeliveryStatus.InQueue));
        api.StatusItems.Add(new NikSmsStatusItem(lostGuid, (byte)NikSmsDeliveryStatus.NotFound));

        // Advance past lease + 2m crash grace window
        _clock.Advance(TimeSpan.FromMinutes(3));
        await recovery.ProcessRecoveryOnceAsync(_ctx, "recovery");

        Assert.Equal(0, api.SingleCalls + api.GroupCalls + api.PtpCalls + api.OtpCalls);
        var statsAfterRecovery = await _repo.GetQueueStatsAsync();
        Assert.Equal(1, statsAfterRecovery.Sent);        // confirmedId promoted without re-sending!
        Assert.Equal(1, statsAfterRecovery.PendingBulk); // lostId safely requeued!

        // Now mark confirmedGuid as Delivered and run DeliverySyncProcessor after +30s
        api.StatusItems.Clear();
        api.StatusItems.Add(new NikSmsStatusItem(confirmedGuid, (byte)NikSmsDeliveryStatus.Sent));
        _clock.Advance(TimeSpan.FromSeconds(30));

        var synced = await delivery.ProcessOnceAsync(_ctx);
        Assert.Equal(1, synced);
        var statsAfterDelivery = await _repo.GetQueueStatsAsync();
        Assert.Equal(1, statsAfterDelivery.Delivered);

        // Simulate CreditBlocked auto-pause -> credit replenished -> TryAutoRecover resets breaker & resumes lanes
        breaker.Trip(CircuitBreakerTripKind.InsufficientCredit, "CREDIT_BLOCKED", "کمبود شارژ", "Low credit", canAutoRecoverByCreditCheck: true);
        orchestrator.ApplyCircuitBreakerAutoPause("کمبود شارژ");
        Assert.False(await recovery.TryAutoRecoverCircuitBreakerAsync(_ctx)); // CreditBalance is 0

        api.CreditBalance = 50_000m;
        Assert.True(await recovery.TryAutoRecoverCircuitBreakerAsync(_ctx));
        Assert.False(breaker.GetState().IsOpen);
        Assert.Equal(WorkerRunState.Running, orchestrator.GetLaneState(WorkerLane.Bulk));
        Assert.Equal(WorkerRunState.Running, orchestrator.GetLaneState(WorkerLane.Otp));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }
}
