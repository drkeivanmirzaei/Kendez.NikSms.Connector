using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NikSms.Connector.Core.Enums;
using NikSms.Connector.Host.Api;
using NikSms.Connector.NikSmsClient.Abstractions;
using NikSms.Connector.NikSmsClient.Models;

namespace NikSms.Connector.Tests;

[Collection("AdminHostIntegration")]
public sealed class AdminApiIntegrationTests : IDisposable
{
    private sealed class StubNikSmsApiClient : INikSmsApiClient
    {
        public Task<NikSmsApiResult<NikSmsSendResult>> SendSingleAsync(string baseUrl, SingleSendRequest request, CancellationToken ct = default) =>
            Task.FromResult(new NikSmsApiResult<NikSmsSendResult>
            {
                Outcome = NikSmsOutcomeKind.Success,
                HttpStatusCode = 200,
                Data = new NikSmsSendResult(NikSmsMessageStatus.Successful, "", "op-direct", [request.MessageId ?? "m-1"])
            });

        public Task<NikSmsApiResult<NikSmsSendResult>> SendOtpAsync(string baseUrl, SingleSendRequest request, CancellationToken ct = default) =>
            SendSingleAsync(baseUrl, request, ct);

        public Task<NikSmsApiResult<NikSmsSendResult>> SendGroupAsync(string baseUrl, GroupSendRequest request, CancellationToken ct = default) =>
            Task.FromResult(new NikSmsApiResult<NikSmsSendResult>
            {
                Outcome = NikSmsOutcomeKind.Success,
                HttpStatusCode = 200,
                Data = new NikSmsSendResult(NikSmsMessageStatus.Successful, "", "op-grp", [])
            });

        public Task<NikSmsApiResult<NikSmsSendResult>> SendPtpAsync(string baseUrl, PtpSendRequest request, CancellationToken ct = default) =>
            Task.FromResult(new NikSmsApiResult<NikSmsSendResult>
            {
                Outcome = NikSmsOutcomeKind.Success,
                HttpStatusCode = 200,
                Data = new NikSmsSendResult(NikSmsMessageStatus.Successful, "", "op-ptp", [])
            });

        public Task<NikSmsApiResult<IReadOnlyList<NikSmsStatusItem>>> GetSmsStatusAsync(string baseUrl, SmsStatusBatchRequest request, CancellationToken ct = default) =>
            Task.FromResult(new NikSmsApiResult<IReadOnlyList<NikSmsStatusItem>>
            {
                Outcome = NikSmsOutcomeKind.Success,
                HttpStatusCode = 200,
                Data = []
            });

        public Task<NikSmsApiResult<NikSmsCreditInfo>> GetCreditAsync(string baseUrl, string apiKey, CancellationToken ct = default) =>
            Task.FromResult(new NikSmsApiResult<NikSmsCreditInfo>
            {
                Outcome = NikSmsOutcomeKind.Success,
                HttpStatusCode = 200,
                Data = new NikSmsCreditInfo(15_000_000m, 1)
            });

        public Task<NikSmsApiResult<NikSmsExpireDateInfo>> GetPanelExpireDateAsync(string baseUrl, string apiKey, CancellationToken ct = default) =>
            Task.FromResult(new NikSmsApiResult<NikSmsExpireDateInfo>
            {
                Outcome = NikSmsOutcomeKind.Success,
                HttpStatusCode = 200,
                Data = new NikSmsExpireDateInfo(DateTime.UtcNow.AddMonths(6))
            });
    }

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"niksms-api-{Guid.NewGuid():N}");
    private readonly string _dbPath;
    private readonly string _connString;
    private readonly string? _prevDataDirEnv;
    private readonly WebApplicationFactory<Program> _factory;

    public AdminApiIntegrationTests()
    {
        Directory.CreateDirectory(_tempDir);
        _dbPath = Path.Combine(_tempDir, "connector_test.db");
        _connString = $"Data Source={_dbPath};Mode=ReadWriteCreate";
        _prevDataDirEnv = Environment.GetEnvironmentVariable("NIKSMS_CONNECTOR_DATA_DIR");
        Environment.SetEnvironmentVariable("NIKSMS_CONNECTOR_DATA_DIR", _tempDir);

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<INikSmsApiClient>();
                services.AddSingleton<INikSmsApiClient, StubNikSmsApiClient>();
            });
        });
    }

    [Fact]
    public async Task FullAdminLifecycle_SetupDashboardWorkersMessagesSseAndAuthLockout()
    {
        using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });

        // 1. Unauthenticated admin access is rejected
        var unauthDash = await client.GetAsync("/api/admin/dashboard");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthDash.StatusCode);

        // 2. Initialize admin password & receive session cookie
        var initRes = await client.PostAsJsonAsync("/api/setup/init-admin", new InitAdminRequest("Admin@12345", "fa"), JsonOpts);
        initRes.EnsureSuccessStatusCode();
        var authStatus = await initRes.Content.ReadFromJsonAsync<AuthStatusResponse>(JsonOpts);
        Assert.True(authStatus!.IsAuthenticated);
        Assert.True(authStatus.HasAdminPassword);

        // Second init-admin attempt must return Conflict
        var secondInit = await client.PostAsJsonAsync("/api/setup/init-admin", new InitAdminRequest("Other@12345", "en"), JsonOpts);
        Assert.Equal(HttpStatusCode.Conflict, secondInit.StatusCode);

        // 3. Test NikSms credentials, generate DBA scripts, create table & test DB permissions
        const string plainApiKey = "secret-api-guid-987654321";
        var nikRes = await client.PostAsJsonAsync("/api/setup/test-niksms", new TestNikSmsRequest("https://webservice.niksms.com", plainApiKey), JsonOpts);
        nikRes.EnsureSuccessStatusCode();
        var nikBody = await nikRes.Content.ReadFromJsonAsync<TestNikSmsResponse>(JsonOpts);
        Assert.True(nikBody!.Success);
        Assert.Equal(15_000_000m, nikBody.CreditBalance);

        var dbaRes = await client.PostAsJsonAsync("/api/setup/dba-scripts", new DbTargetRequest(DatabaseEngine.SqlServer, null, "dbo", "niksms_outbox"), JsonOpts);
        dbaRes.EnsureSuccessStatusCode();

        var createRes = await client.PostAsJsonAsync("/api/setup/create-table", new DbTargetRequest(DatabaseEngine.Sqlite, _connString, null, "niksms_outbox"), JsonOpts);
        createRes.EnsureSuccessStatusCode();

        // 4. Complete wizard setup
        var completeRes = await client.PostAsJsonAsync("/api/setup/complete", new CompleteSetupRequest(
            "fa",
            "https://webservice.niksms.com",
            plainApiKey,
            "",
            true,
            DatabaseEngine.Sqlite,
            _connString,
            null,
            "niksms_outbox"), JsonOpts);
        completeRes.EnsureSuccessStatusCode();

        // 5. Pause & resume workers (with and without body)
        var pauseBulk = await client.PostAsJsonAsync("/api/admin/workers/pause", new WorkerControlRequest(WorkerLane.Bulk), JsonOpts);
        pauseBulk.EnsureSuccessStatusCode();
        var resumeAll = await client.PostAsync("/api/admin/workers/resume", null);
        resumeAll.EnsureSuccessStatusCode();

        // Pause Bulk before inserting outbox test SMS so it stays Pending for Messages query test
        await client.PostAsJsonAsync("/api/admin/workers/pause", new WorkerControlRequest(WorkerLane.Bulk), JsonOpts);

        // 6. Send test SMS (outbox + direct), query messages & cancel
        var outboxSms = await client.PostAsJsonAsync("/api/admin/messages/test-sms",
            new TestSmsRequest("09123456789", "تست اوت‌باکس", null, false, "outbox"), JsonOpts);
        outboxSms.EnsureSuccessStatusCode();
        var outboxSmsBody = await outboxSms.Content.ReadFromJsonAsync<TestSmsResponse>(JsonOpts);
        Assert.True(outboxSmsBody!.Accepted);
        Assert.True(outboxSmsBody.OutboxId > 0);

        var directSms = await client.PostAsJsonAsync("/api/admin/messages/test-sms",
            new TestSmsRequest("09123456789", "تست مستقیم", null, true, "direct"), JsonOpts);
        directSms.EnsureSuccessStatusCode();
        var directSmsBody = await directSms.Content.ReadFromJsonAsync<TestSmsResponse>(JsonOpts);
        Assert.True(directSmsBody!.Accepted);
        Assert.Equal("op-direct", directSmsBody.OperationId);

        var msgsRes = await client.GetAsync("/api/admin/messages?search=09123456789");
        msgsRes.EnsureSuccessStatusCode();
        var msgsJson = await msgsRes.Content.ReadAsStringAsync();
        Assert.Contains("09123456789", msgsJson);

        var cancelRes = await client.PostAsJsonAsync("/api/admin/messages/cancel",
            new MessageIdsRequest([outboxSmsBody.OutboxId!.Value]), JsonOpts);
        cancelRes.EnsureSuccessStatusCode();

        // 7. SQL transparency, redacted settings & diagnostics export must NEVER leak secrets
        var sqlRes = await client.GetAsync("/api/admin/sql-transparency");
        sqlRes.EnsureSuccessStatusCode();

        var settingsRes = await client.GetAsync("/api/admin/settings");
        settingsRes.EnsureSuccessStatusCode();
        var settingsText = await settingsRes.Content.ReadAsStringAsync();
        Assert.DoesNotContain(plainApiKey, settingsText, StringComparison.Ordinal);
        Assert.DoesNotContain(_connString, settingsText, StringComparison.Ordinal);

        var diagRes = await client.GetAsync("/api/admin/diagnostics/export");
        diagRes.EnsureSuccessStatusCode();
        var diagText = await diagRes.Content.ReadAsStringAsync();
        Assert.DoesNotContain(plainApiKey, diagText, StringComparison.Ordinal);
        Assert.DoesNotContain(_connString, diagText, StringComparison.Ordinal);

        // 8. Live SSE stream emits initial snapshot event
        using var sseCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var sseResponse = await client.GetAsync("/api/admin/events", HttpCompletionOption.ResponseHeadersRead, sseCts.Token);
        sseResponse.EnsureSuccessStatusCode();
        Assert.Equal("text/event-stream", sseResponse.Content.Headers.ContentType?.MediaType);
        await using var stream = await sseResponse.Content.ReadAsStreamAsync(sseCts.Token);
        using var reader = new StreamReader(stream);
        var firstLine = await reader.ReadLineAsync(sseCts.Token);
        Assert.Equal("event: snapshot", firstLine);

        // 9. Logout and brute-force lockout after 5 wrong password attempts -> 6th returns 429
        await client.PostAsync("/api/auth/logout", null);
        for (var i = 0; i < 5; i++)
        {
            var badLogin = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("WrongPass"), JsonOpts);
            Assert.Equal(HttpStatusCode.Unauthorized, badLogin.StatusCode);
        }

        var lockedOut = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("Admin@12345"), JsonOpts);
        Assert.Equal(HttpStatusCode.TooManyRequests, lockedOut.StatusCode);
    }

    [Fact]
    public async Task EmbeddedWebUi_ServesOfflineHtmlAtRootAnd404ForUnknownApiRoute()
    {
        using var client = _factory.CreateClient();

        var rootRes = await client.GetAsync("/");
        rootRes.EnsureSuccessStatusCode();
        Assert.Equal("text/html", rootRes.Content.Headers.ContentType?.MediaType);

        var html = await rootRes.Content.ReadAsStringAsync();
        Assert.Contains("<div id=\"root\">", html, StringComparison.Ordinal);
        Assert.DoesNotContain("http://", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("https://", html, StringComparison.OrdinalIgnoreCase);

        var unknownApi = await client.GetAsync("/api/does-not-exist");
        Assert.Equal(HttpStatusCode.NotFound, unknownApi.StatusCode);
    }

    public void Dispose()
    {
        _factory.Dispose();
        SqliteConnection.ClearAllPools();
        Environment.SetEnvironmentVariable("NIKSMS_CONNECTOR_DATA_DIR", _prevDataDirEnv);
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }
}
