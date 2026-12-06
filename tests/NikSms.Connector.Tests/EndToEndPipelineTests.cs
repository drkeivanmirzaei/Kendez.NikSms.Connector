using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using NikSms.Connector.Core.Enums;
using NikSms.Connector.Core.Models;
using NikSms.Connector.Data.Dialects;
using NikSms.Connector.Data.Models;
using NikSms.Connector.Data.Repositories;
using NikSms.Connector.Host.Workers.Orchestration;
using NikSms.Connector.Host.Workers.Processors;
using NikSms.Connector.NikSmsClient.Client;
using NikSms.Connector.NikSmsClient.Models;
using NikSms.Connector.NikSmsClient.RateLimiting;
using NikSms.Connector.NikSmsClient.Resilience;

namespace NikSms.Connector.Tests;

public sealed class EndToEndPipelineTests : IDisposable
{
    private sealed class AdjustableClock(DateTimeOffset startUtc) : TimeProvider
    {
        private DateTimeOffset _now = startUtc;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan delta) => _now = _now.Add(delta);
    }

    private sealed class ScriptedHttpHandler(Func<HttpRequestMessage, string, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public ConcurrentQueue<(string Path, string Body)> Requests { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            Requests.Enqueue((request.RequestUri!.AbsolutePath, body));
            return responder(request, body);
        }
    }

    private const string BaseUrl = "https://webservice.niksms.com";
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"niksms-e2e-{Guid.NewGuid():N}");
    private readonly string _dbPath;
    private readonly AdjustableClock _clock = new(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
    private readonly OutboxRepository _repo;
    private readonly RuntimeContextSnapshot _ctx;

    public EndToEndPipelineTests()
    {
        Directory.CreateDirectory(_tempDir);
        _dbPath = Path.Combine(_tempDir, "e2e_outbox.db");
        var connString = $"Data Source={_dbPath};Mode=ReadWriteCreate";
        _repo = new OutboxRepository(new DbDialectFactory().Resolve(DatabaseEngine.Sqlite), connString, null, "niksms_outbox");
        _repo.EnsureTableCreatedAsync().GetAwaiter().GetResult();

        var config = new ConnectorConfig
        {
            IsSetupCompleted = true,
            UiLanguage = "fa",
            NikSms = new NikSmsSettings { ApiBaseUrl = BaseUrl },
            Database = new DatabaseSettings { Engine = DatabaseEngine.Sqlite, TableName = "niksms_outbox" },
            Workers = new WorkerSettings
            {
                GroupBatchSize = 20,
                PtpBatchSize = 20,
                StatusBatchSize = 50,
                GroupRps = 20,
                PtpRps = 20,
                SingleRps = 20,
                OtpRps = 20,
                InquiryRps = 40,
                DeliveryInitialDelaySeconds = 20
            }
        };
        _ctx = new RuntimeContextSnapshot(config, "e2e-api-key", _repo);
    }

    [Fact]
    public async Task Http429Storm_RequeuesWithoutRetryPenalty_ThrottlesLimiter_AndRecoversCleanly()
    {
        var callCount = 0;
        var handler = new ScriptedHttpHandler((_, _) =>
        {
            callCount++;
            if (callCount == 1)
            {
                var r = JsonResponse(HttpStatusCode.TooManyRequests, """
                    {"isSuccess":false,"errorCode":"RATE_LIMIT_EXCEEDED","message":"RATE_LIMIT_EXCEEDED","data":{"haveAccess":false,"blockType":14,"message":"Rate limit exceeded"}}
                    """);
                r.Headers.Add("X-RateLimit-Limit", "8");
                r.Headers.Add("Retry-After", "1");
                return r;
            }

            return JsonResponse(HttpStatusCode.OK, """
                {"isSuccess":true,"message":"","data":{"result":{"status":1,"message":"","operationId":"op-429-recovered","messageIds":[]}}}
                """);
        });

        using var limiter = new AdaptiveRateLimiter(_ctx.Config.Workers);
        var api = new NikSmsApiClient(new HttpClient(handler), limiter);
        var breaker = new AccountCircuitBreaker(_clock);
        var orchestrator = new WorkerOrchestrator();
        var metrics = new RuntimeMetricsTracker(_clock);
        var bulk = new BulkSendProcessor(api, breaker, orchestrator, metrics, NullLogger<BulkSendProcessor>.Instance, _clock);

        var t0 = _clock.GetUtcNow().UtcDateTime;
        for (var i = 0; i < 3; i++)
            await _repo.InsertTestMessageAsync($"0912000100{i}", "پیام گروهی تست 429", null, false, $"rl-{i}", t0);

        Assert.Equal(3, await bulk.ProcessOnceAsync(_ctx, "w-e2e"));
        Assert.False(breaker.GetState().IsOpen);
        Assert.Equal(7, limiter.GetSnapshot()[NikSmsRateCategory.Group].EffectiveRps);

        var pageAfter429 = await _repo.QueryMessagesAsync(new OutboxQueryFilter(Page: 1, PageSize: 10));
        Assert.Equal(3, pageAfter429.TotalCount);
        Assert.All(pageAfter429.Items, row =>
        {
            Assert.Equal(OutboxState.Pending, row.State);
            Assert.Equal(0, row.RetryCount);
            Assert.Equal("RATE_LIMIT_EXCEEDED", row.ErrorCode);
        });

        // Before Retry-After (1s) elapses -> nothing claimed
        _clock.Advance(TimeSpan.FromMilliseconds(500));
        Assert.Equal(0, await bulk.ProcessOnceAsync(_ctx, "w-e2e"));

        // After Retry-After elapses -> recovers and sends all 3 as one group call
        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(3, await bulk.ProcessOnceAsync(_ctx, "w-e2e"));

        var stats = await _repo.GetQueueStatsAsync();
        Assert.Equal(3, stats.Sent);
        Assert.Equal(0, stats.PendingBulk);
        Assert.Equal(2, handler.Requests.Count);
        Assert.All(handler.Requests, req => Assert.Equal("/api/v1/web-service/sms/send/group", req.Path));
    }

    [Fact]
    public async Task TransientHttp503_IncrementsBackoffUpToMaxRetries_ThenMarksFailed()
    {
        var handler = new ScriptedHttpHandler((_, _) => JsonResponse(HttpStatusCode.ServiceUnavailable, """
            {"isSuccess":false,"errorCode":"UPSTREAM_503","message":"Service unavailable"}
            """));

        var api = new NikSmsApiClient(new HttpClient(handler));
        var breaker = new AccountCircuitBreaker(_clock);
        var orchestrator = new WorkerOrchestrator();
        var metrics = new RuntimeMetricsTracker(_clock);
        var bulk = new BulkSendProcessor(api, breaker, orchestrator, metrics, NullLogger<BulkSendProcessor>.Instance, _clock);

        const int maxRetries = 8;
        var id = await _repo.InsertTestMessageAsync("09121234567", "تست خطای موقت 503", null, false, "e2e-503", _clock.GetUtcNow().UtcDateTime);

        for (var attempt = 1; attempt <= maxRetries; attempt++)
        {
            Assert.Equal(1, await bulk.ProcessOnceAsync(_ctx, "w-503"));
            var row = (await _repo.QueryMessagesAsync(new OutboxQueryFilter(Search: "09121234567"))).Items.Single(x => x.Id == id);
            Assert.Equal(OutboxState.Pending, row.State);
            Assert.Equal(attempt, row.RetryCount);
            Assert.NotNull(row.NextRetryAt);

            var delay = row.NextRetryAt!.Value - _clock.GetUtcNow().UtcDateTime + TimeSpan.FromSeconds(1);
            _clock.Advance(delay);
        }

        // Next call after MaxRetries (8) transitions permanently to Failed
        Assert.Equal(1, await bulk.ProcessOnceAsync(_ctx, "w-503"));
        var finalRow = (await _repo.QueryMessagesAsync(new OutboxQueryFilter(Search: "09121234567"))).Items.Single(x => x.Id == id);
        Assert.Equal(OutboxState.Failed, finalRow.State);
        Assert.Equal("UPSTREAM_503", finalRow.ErrorCode);
        Assert.Equal(maxRetries + 1, handler.Requests.Count);
    }

    [Fact]
    public async Task Http401BlockTypes_TripCircuitBreaker_AutoPauseAllSendLanes_AndRequeueWithoutPenalty()
    {
        var currentBlockType = (int)NikSmsBlockType.IpBlocked;
        var handler = new ScriptedHttpHandler((_, _) => JsonResponse(
            HttpStatusCode.Unauthorized,
            JsonSerializer.Serialize(new
            {
                isSuccess = false,
                message = "NOT_AUTHORIZED",
                data = new { haveAccess = false, blockType = currentBlockType, message = $"Blocked {currentBlockType}" }
            })));

        var api = new NikSmsApiClient(new HttpClient(handler));
        var breaker = new AccountCircuitBreaker(_clock);
        var orchestrator = new WorkerOrchestrator();
        var metrics = new RuntimeMetricsTracker(_clock);
        var bulk = new BulkSendProcessor(api, breaker, orchestrator, metrics, NullLogger<BulkSendProcessor>.Instance, _clock);

        var t0 = _clock.GetUtcNow().UtcDateTime;
        var id = await _repo.InsertTestMessageAsync("09127654321", "تست بلاک 401", null, false, "e2e-401", t0);

        Assert.Equal(1, await bulk.ProcessOnceAsync(_ctx, "w-401"));
        var ipState = breaker.GetState();
        Assert.True(ipState.IsOpen);
        Assert.Equal(CircuitBreakerTripKind.PanelOrApiBlocked, ipState.Kind);
        Assert.False(ipState.CanAutoRecoverByCreditCheck);
        Assert.Equal(WorkerRunState.AutoPaused, orchestrator.GetLaneState(WorkerLane.Bulk));
        Assert.Equal(WorkerRunState.AutoPaused, orchestrator.GetLaneState(WorkerLane.Otp));

        var rowAfterIpBlock = (await _repo.QueryMessagesAsync(new OutboxQueryFilter(Search: "09127654321"))).Items.Single(x => x.Id == id);
        Assert.Equal(OutboxState.Pending, rowAfterIpBlock.State);
        Assert.Equal(0, rowAfterIpBlock.RetryCount);

        // Reset breaker & resume lanes, advance past 15s requeue delay, verify CreditBlocked (3)
        breaker.Reset();
        await orchestrator.ResumeAllAsync();
        currentBlockType = (int)NikSmsBlockType.CreditBlocked;
        _clock.Advance(TimeSpan.FromSeconds(16));

        Assert.Equal(1, await bulk.ProcessOnceAsync(_ctx, "w-401"));
        var creditState = breaker.GetState();
        Assert.True(creditState.IsOpen);
        Assert.Equal(CircuitBreakerTripKind.InsufficientCredit, creditState.Kind);
        Assert.True(creditState.CanAutoRecoverByCreditCheck);
        Assert.Equal(WorkerRunState.AutoPaused, orchestrator.GetLaneState(WorkerLane.Bulk));
        Assert.Equal(WorkerRunState.AutoPaused, orchestrator.GetLaneState(WorkerLane.Otp));
    }

    [Fact]
    public async Task RealHttpCrashRecovery_ConfirmsInQueueWithoutResend_AndResendsNotFound()
    {
        var t0 = _clock.GetUtcNow().UtcDateTime;
        for (var i = 0; i < 4; i++)
            await _repo.InsertTestMessageAsync($"0912888000{i}", $"پیام ریکاوری {i}", null, false, $"rec-{i}", t0);

        var claimed = await _repo.ClaimPendingAsync(false, 10, "crashed-worker", 30, t0);
        Assert.Equal(4, claimed.Count);

        var confirmedGuids = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            claimed[0].NikSmsMessageId!,
            claimed[1].NikSmsMessageId!
        };

        var handler = new ScriptedHttpHandler((req, body) =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/v1/web-service/sms/status/niksms")
            {
                using var doc = JsonDocument.Parse(body);
                var ids = doc.RootElement.GetProperty("MessageIds").EnumerateArray().Select(e => e.GetString()!).ToArray();
                var resultItems = ids.Select(id => new
                {
                    messageId = id,
                    status = confirmedGuids.Contains(id) ? (byte)NikSmsDeliveryStatus.InQueue : (byte)NikSmsDeliveryStatus.NotFound
                });
                var json = JsonSerializer.Serialize(new { isSuccess = true, message = "", data = new { result = resultItems } });
                return JsonResponse(HttpStatusCode.OK, json);
            }

            return JsonResponse(HttpStatusCode.OK, """
                {"isSuccess":true,"message":"","data":{"result":{"status":1,"message":"","operationId":"op-resend","messageIds":[]}}}
                """);
        });

        var api = new NikSmsApiClient(new HttpClient(handler));
        var breaker = new AccountCircuitBreaker(_clock);
        var orchestrator = new WorkerOrchestrator();
        var metrics = new RuntimeMetricsTracker(_clock);

        var recovery = new LeaseRecoveryProcessor(api, breaker, orchestrator, metrics, NullLogger<LeaseRecoveryProcessor>.Instance, _clock);
        var bulk = new BulkSendProcessor(api, breaker, orchestrator, metrics, NullLogger<BulkSendProcessor>.Instance, _clock);

        // Past lease (30s) + 2m grace window
        _clock.Advance(TimeSpan.FromMinutes(3));
        await recovery.ProcessRecoveryOnceAsync(_ctx, "recovery");

        // Zero send requests fired during crash recovery; only inquiry checked!
        Assert.Single(handler.Requests);
        Assert.Equal("/api/v1/web-service/sms/status/niksms", handler.Requests.First().Path);

        var afterRecovery = await _repo.GetQueueStatsAsync();
        Assert.Equal(2, afterRecovery.Sent);
        Assert.Equal(2, afterRecovery.PendingBulk);
        Assert.Equal(0, afterRecovery.Processing);

        // Next Bulk tick sends only the 2 NotFound rows via PTP
        Assert.Equal(2, await bulk.ProcessOnceAsync(_ctx, "bulk-after-rec"));
        var finalStats = await _repo.GetQueueStatsAsync();
        Assert.Equal(4, finalStats.Sent);
        Assert.Equal(0, finalStats.PendingBulk);
        Assert.Contains(handler.Requests, r => r.Path == "/api/v1/web-service/sms/send/ptp");
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    private static HttpResponseMessage JsonResponse(HttpStatusCode code, string json) =>
        new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
}
