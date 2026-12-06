using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NikSms.Connector.Core.Enums;
using NikSms.Connector.Core.Logging;
using NikSms.Connector.Data.Dialects;
using NikSms.Connector.Data.Repositories;
using NikSms.Connector.Data.Sql;
using NikSms.Connector.Host.Api;
using NikSms.Connector.NikSmsClient.Abstractions;
using NikSms.Connector.NikSmsClient.Models;

namespace NikSms.Connector.Tests;

[Collection("AdminHostIntegration")]
public sealed partial class DialectContractAndSecurityTests : IDisposable
{
    private sealed class StubNikSmsApiClient : INikSmsApiClient
    {
        public Task<NikSmsApiResult<NikSmsSendResult>> SendSingleAsync(string baseUrl, SingleSendRequest request, CancellationToken ct = default) =>
            Task.FromResult(new NikSmsApiResult<NikSmsSendResult>
            {
                Outcome = NikSmsOutcomeKind.Success,
                HttpStatusCode = 200,
                Data = new NikSmsSendResult(NikSmsMessageStatus.Successful, "", "op-stub", [request.MessageId ?? "m-1"])
            });

        public Task<NikSmsApiResult<NikSmsSendResult>> SendOtpAsync(string baseUrl, SingleSendRequest request, CancellationToken ct = default) =>
            SendSingleAsync(baseUrl, request, ct);

        public Task<NikSmsApiResult<NikSmsSendResult>> SendGroupAsync(string baseUrl, GroupSendRequest request, CancellationToken ct = default) =>
            SendSingleAsync(baseUrl, new SingleSendRequest(), ct);

        public Task<NikSmsApiResult<NikSmsSendResult>> SendPtpAsync(string baseUrl, PtpSendRequest request, CancellationToken ct = default) =>
            SendSingleAsync(baseUrl, new SingleSendRequest(), ct);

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
                Data = new NikSmsCreditInfo(1_000_000m, 1)
            });

        public Task<NikSmsApiResult<NikSmsExpireDateInfo>> GetPanelExpireDateAsync(string baseUrl, string apiKey, CancellationToken ct = default) =>
            Task.FromResult(new NikSmsApiResult<NikSmsExpireDateInfo>
            {
                Outcome = NikSmsOutcomeKind.Success,
                HttpStatusCode = 200,
                Data = new NikSmsExpireDateInfo(DateTime.UtcNow.AddYears(1))
            });
    }

    [GeneratedRegex(@"'([^']|'')*'", RegexOptions.Compiled)]
    private static partial Regex SqlStringLiteralRegex();

    [GeneratedRegex(@"@[A-Za-z_][A-Za-z0-9_]*", RegexOptions.Compiled)]
    private static partial Regex AtParamRegex();

    [GeneratedRegex(@"(?<!:):[A-Za-z_][A-Za-z0-9_]*", RegexOptions.Compiled)]
    private static partial Regex ColonParamRegex();

    private static readonly string[] RequiredOutboxColumns =
    [
        "id",
        "recipient_phone",
        "message_text",
        "sender_number",
        "is_otp",
        "priority",
        "scheduled_at",
        "client_ref_id",
        "created_at",
        "state",
        "niksms_message_id",
        "niksms_operation_id",
        "delivery_status_code",
        "delivery_status_text",
        "retry_count",
        "next_retry_at",
        "next_delivery_check_at",
        "locked_until",
        "worker_id",
        "sent_at",
        "delivered_at",
        "updated_at",
        "error_code",
        "error_message"
    ];

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"niksms-sec-{Guid.NewGuid():N}");
    private readonly string _dbPath;
    private readonly string _connString;
    private readonly string? _prevDataDirEnv;
    private readonly WebApplicationFactory<Program> _factory;

    public DialectContractAndSecurityTests()
    {
        Directory.CreateDirectory(_tempDir);
        _dbPath = Path.Combine(_tempDir, "sec_test.db");
        _connString = $"Data Source={_dbPath};Mode=ReadWriteCreate;Password=SqlPass!Sentinel999";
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

    [Theory]
    [InlineData(DatabaseEngine.SqlServer)]
    [InlineData(DatabaseEngine.PostgreSql)]
    [InlineData(DatabaseEngine.MySql)]
    [InlineData(DatabaseEngine.Oracle)]
    [InlineData(DatabaseEngine.Sqlite)]
    public void AllFiveDialects_DefineAll24OutboxColumns_AndConsistentParameterPrefixes(DatabaseEngine engine)
    {
        var factory = new DbDialectFactory();
        var dialect = factory.Resolve(engine);
        var ddlBundle = dialect.GenerateDbaScripts("sms_schema", "niksms_outbox", "niksms_worker");

        foreach (var col in RequiredOutboxColumns)
        {
            Assert.Contains(col, ddlBundle.CreateTableSql, StringComparison.OrdinalIgnoreCase);
        }

        var repo = new OutboxRepository(dialect, "Data Source=:memory:", "sms_schema", "niksms_outbox");
        var snapshot = repo.GetSqlTransparency();

        Assert.Contains("PermissionCheckSelect", snapshot.Queries.Keys);
        Assert.Contains("PermissionCheckUpdate", snapshot.Queries.Keys);
        Assert.Contains("ClaimPending", snapshot.Queries.Keys);
        Assert.Contains("ClaimExpiredLease", snapshot.Queries.Keys);
        Assert.Contains("MarkSent", snapshot.Queries.Keys);
        Assert.Contains("MarkRetry", snapshot.Queries.Keys);
        Assert.Contains("MarkFailed", snapshot.Queries.Keys);
        Assert.Contains("SelectDueForDelivery", snapshot.Queries.Keys);
        Assert.Contains("MarkDeliveryUpdate", snapshot.Queries.Keys);
        Assert.Contains("GetQueueStats", snapshot.Queries.Keys);

        foreach (var (name, sql) in snapshot.Queries)
        {
            var strippedSql = SqlStringLiteralRegex().Replace(sql, "''");
            if (engine == DatabaseEngine.Oracle)
            {
                Assert.False(AtParamRegex().IsMatch(strippedSql), $"Oracle query '{name}' leaked '@' parameter prefix: {sql}");
            }
            else
            {
                Assert.False(ColonParamRegex().IsMatch(strippedSql), $"{engine} query '{name}' leaked ':' parameter prefix: {sql}");
            }
        }
    }

    [Theory]
    [InlineData("niksms_outbox; DROP TABLE x--")]
    [InlineData("niksms outbox")]
    [InlineData("niksms\"outbox")]
    [InlineData("niksms`outbox")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")] // 65 chars (> 64 limit)
    public void SqlIdentifierGuard_AndOutboxRepository_RejectInjectionPayloads(string maliciousIdentifier)
    {
        Assert.Throws<ArgumentException>(() => SqlIdentifierGuard.ValidateRequiredIdentifier(maliciousIdentifier, "tableName"));
        Assert.Throws<ArgumentException>(() => SqlIdentifierGuard.ValidateOptionalSchema(maliciousIdentifier));

        var sqlite = new DbDialectFactory().Resolve(DatabaseEngine.Sqlite);
        Assert.Throws<ArgumentException>(() => new OutboxRepository(sqlite, "Data Source=:memory:", null, maliciousIdentifier));
    }

    [Fact]
    public async Task UnauthenticatedRequests_ToAllProtectedAdminEndpoints_ReturnUnauthorized()
    {
        using var client = _factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/admin/dashboard")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/admin/settings")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/admin/messages")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/admin/sql-transparency")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/admin/logs")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/admin/diagnostics/export")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync("/api/admin/workers/start", null)).StatusCode);
    }

    [Fact]
    public async Task DiagnosticsExportAndLogs_NeverLeakApiKeyDbPasswordOrAdminPassword()
    {
        const string adminPass = "Admin!Sentinel888";
        const string sentinelApiKey = "SENTINEL_API_KEY_987654321";
        var plainSqliteConn = $"Data Source={_dbPath};Mode=ReadWriteCreate";

        using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });

        var initRes = await client.PostAsJsonAsync("/api/setup/init-admin", new InitAdminRequest(adminPass, "en"), JsonOpts);
        initRes.EnsureSuccessStatusCode();

        var createRes = await client.PostAsJsonAsync("/api/setup/create-table",
            new DbTargetRequest(DatabaseEngine.Sqlite, plainSqliteConn, null, "niksms_outbox"), JsonOpts);
        createRes.EnsureSuccessStatusCode();

        var completeRes = await client.PostAsJsonAsync("/api/setup/complete", new CompleteSetupRequest(
            "en",
            "https://webservice.niksms.com",
            sentinelApiKey,
            "",
            true,
            DatabaseEngine.Sqlite,
            plainSqliteConn,
            null,
            "niksms_outbox"), JsonOpts);
        completeRes.EnsureSuccessStatusCode();

        var liveLogs = _factory.Services.GetRequiredService<ILiveLogStore>();
        liveLogs.Append(
            Microsoft.Extensions.Logging.LogLevel.Warning,
            "SecurityAudit",
            $"Request failed for apiKey={sentinelApiKey} password={adminPass} Server=10.0.0.1;Password=DbSecret999;");

        var logsRes = await client.GetAsync("/api/admin/logs?maxCount=100");
        logsRes.EnsureSuccessStatusCode();
        var logsBody = await logsRes.Content.ReadAsStringAsync();
        Assert.DoesNotContain(sentinelApiKey, logsBody, StringComparison.Ordinal);
        Assert.DoesNotContain(adminPass, logsBody, StringComparison.Ordinal);
        Assert.DoesNotContain("DbSecret999", logsBody, StringComparison.Ordinal);
        Assert.Contains("***REDACTED***", logsBody, StringComparison.Ordinal);

        var diagRes = await client.GetAsync("/api/admin/diagnostics/export");
        diagRes.EnsureSuccessStatusCode();
        var contentDisposition = diagRes.Content.Headers.ContentDisposition?.ToString() ?? string.Empty;
        Assert.Contains("niksms-connector-diagnostics.json", contentDisposition, StringComparison.Ordinal);

        var diagJson = await diagRes.Content.ReadAsStringAsync();
        Assert.DoesNotContain(sentinelApiKey, diagJson, StringComparison.Ordinal);
        Assert.DoesNotContain(adminPass, diagJson, StringComparison.Ordinal);
        Assert.DoesNotContain(plainSqliteConn, diagJson, StringComparison.Ordinal);
        Assert.DoesNotContain("DbSecret999", diagJson, StringComparison.Ordinal);

        using var doc = JsonDocument.Parse(diagJson);
        Assert.Equal("NikSms Connector", doc.RootElement.GetProperty("product").GetString());
        Assert.Equal("Sqlite", doc.RootElement.GetProperty("dashboard").GetProperty("engine").GetString());
        Assert.Contains("niksms_outbox", doc.RootElement.GetProperty("dashboard").GetProperty("qualifiedTable").GetString(), StringComparison.Ordinal);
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
