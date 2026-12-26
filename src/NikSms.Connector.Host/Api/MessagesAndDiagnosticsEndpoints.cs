using System.Text.Json;
using System.Text.Json.Serialization;
using NikSms.Connector.Core.Configuration;
using NikSms.Connector.Core.Enums;
using NikSms.Connector.Core.Logging;
using NikSms.Connector.Core.Security;
using NikSms.Connector.Data.Dialects;
using NikSms.Connector.Data.Models;
using NikSms.Connector.Host.Security;
using NikSms.Connector.Host.Workers.Orchestration;
using NikSms.Connector.NikSmsClient.Abstractions;
using NikSms.Connector.NikSmsClient.Models;
using NikSms.Connector.NikSmsClient.RateLimiting;
using NikSms.Connector.NikSmsClient.Resilience;
using NikSms.Connector.NikSmsClient.Validation;

namespace NikSms.Connector.Host.Api;

public static class MessagesAndDiagnosticsEndpoints
{
    private static readonly JsonSerializerOptions SseJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    public static IEndpointRouteBuilder MapMessagesAndDiagnosticsEndpoints(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/api/admin").AddEndpointFilter(new AdminAuthEndpointFilter());

        admin.MapGet("/messages", async (
            OutboxState? state,
            bool? isOtp,
            string? search,
            DateTime? fromUtc,
            DateTime? toUtc,
            int? page,
            int? pageSize,
            ConnectorRuntimeContext runtimeContext,
            CancellationToken ct) =>
        {
            var ctx = await runtimeContext.TryGetSnapshotAsync(ct).ConfigureAwait(false);
            if (ctx is null)
                return Results.Conflict(new { error = "Connector setup is not completed." });

            var result = await ctx.Repository.QueryMessagesAsync(
                new OutboxQueryFilter(state, isOtp, search, fromUtc, toUtc, Math.Max(1, page ?? 1), Math.Clamp(pageSize ?? 50, 1, 200)),
                ct).ConfigureAwait(false);

            return Results.Ok(result);
        });

        admin.MapPost("/messages/retry", async (
            HttpContext httpContext,
            ConnectorRuntimeContext runtimeContext,
            CancellationToken ct) =>
        {
            var ctx = await runtimeContext.TryGetSnapshotAsync(ct).ConfigureAwait(false);
            if (ctx is null)
                return Results.Conflict(new { error = "Connector setup is not completed." });

            var body = await DashboardAndWorkerEndpoints.ReadOptionalJsonAsync<MessageIdsRequest>(httpContext.Request, ct)
                .ConfigureAwait(false);
            var affected = await ctx.Repository.RetryFailedAsync(body?.Ids, DateTime.UtcNow, ct).ConfigureAwait(false);
            return Results.Ok(new { affected });
        });

        admin.MapPost("/messages/cancel", async (
            HttpContext httpContext,
            ConnectorRuntimeContext runtimeContext,
            CancellationToken ct) =>
        {
            var ctx = await runtimeContext.TryGetSnapshotAsync(ct).ConfigureAwait(false);
            if (ctx is null)
                return Results.Conflict(new { error = "Connector setup is not completed." });

            var body = await DashboardAndWorkerEndpoints.ReadOptionalJsonAsync<MessageIdsRequest>(httpContext.Request, ct)
                .ConfigureAwait(false);
            var affected = await ctx.Repository.CancelPendingAsync(body?.Ids, DateTime.UtcNow, ct).ConfigureAwait(false);
            return Results.Ok(new { affected });
        });

        admin.MapPost("/messages/test-sms", async (
            TestSmsRequest request,
            ConnectorRuntimeContext runtimeContext,
            INikSmsApiClient apiClient,
            CancellationToken ct) =>
        {
            var ctx = await runtimeContext.TryGetSnapshotAsync(ct).ConfigureAwait(false);
            if (ctx is null)
                return Results.Conflict(new { error = "Connector setup is not completed." });

            if (string.IsNullOrWhiteSpace(request.MessageText))
                return Results.BadRequest(new { error = "Message text is required." });

            if (!PhoneNumberValidator.TryNormalizeIranMobile(request.RecipientPhone, out var normalizedPhone))
                return Results.BadRequest(new { error = "Invalid Iranian mobile number." });

            if (string.Equals(request.Mode, "direct", StringComparison.OrdinalIgnoreCase))
            {
                var sender = SenderNumberResolver.Resolve(request.SenderNumber, ctx.Config.NikSms);
                var messageId = Guid.NewGuid().ToString("D");
                var sendReq = new SingleSendRequest
                {
                    ApiKey = ctx.ApiKey,
                    SenderNumber = sender,
                    Phone = normalizedPhone,
                    MessageId = messageId,
                    Message = request.MessageText
                };

                var apiRes = request.IsOtp
                    ? await apiClient.SendOtpAsync(ctx.Config.NikSms.ApiBaseUrl, sendReq, ct).ConfigureAwait(false)
                    : await apiClient.SendSingleAsync(ctx.Config.NikSms.ApiBaseUrl, sendReq, ct).ConfigureAwait(false);

                return Results.Ok(new TestSmsResponse(
                    apiRes.IsSuccess,
                    "direct",
                    null,
                    apiRes.Data?.OperationId,
                    apiRes.Data?.MessageIds.FirstOrDefault() ?? messageId,
                    apiRes.ErrorMessage));
            }

            try
            {
                var outboxId = await ctx.Repository.InsertTestMessageAsync(
                    normalizedPhone,
                    request.MessageText,
                    string.IsNullOrWhiteSpace(request.SenderNumber) ? null : request.SenderNumber.Trim(),
                    request.IsOtp,
                    "connector-test-ui",
                    DateTime.UtcNow,
                    ct).ConfigureAwait(false);

                return Results.Ok(new TestSmsResponse(true, "outbox", outboxId, null, null, null));
            }
            catch (Exception ex)
            {
                var isMissingTable = ex.Message.Contains("Invalid object name", StringComparison.OrdinalIgnoreCase)
                    || ex.Message.Contains("does not exist", StringComparison.OrdinalIgnoreCase)
                    || ex.Message.Contains("no such table", StringComparison.OrdinalIgnoreCase)
                    || ex.Message.Contains("doesn't exist", StringComparison.OrdinalIgnoreCase);

                var message = isMissingTable
                    ? $"جدول Outbox ({ctx.Repository.GetSqlTransparency().QualifiedTable}) روی دیتابیس یافت نشد. ابتدا جدول را از بخش شفافیت SQL و DBA بسازید."
                    : $"خطا در درج پیامک تست در دیتابیس: {ex.Message}";

                return Results.BadRequest(new { error = message });
            }
        });

        admin.MapGet("/sql-transparency", async (
            IConfigStore configStore,
            DbDialectFactory dialectFactory,
            ConnectorRuntimeContext runtimeContext,
            CancellationToken ct) =>
        {
            var ctx = await runtimeContext.TryGetSnapshotAsync(ct).ConfigureAwait(false);
            if (ctx is not null)
                return Results.Ok(ctx.Repository.GetSqlTransparency());

            var cfg = await configStore.LoadAsync(ct).ConfigureAwait(false);
            var dialect = dialectFactory.Resolve(cfg.Database.Engine);
            var qualified = dialect.FormatTableName(cfg.Database.SchemaName, cfg.Database.TableName);
            return Results.Ok(new SqlTransparencySnapshot(cfg.Database.Engine, qualified, dialect.BuildTransparencyQueries(qualified)));
        });

        admin.MapGet("/settings", async (
            IConfigStore configStore,
            ISecretProtector secretProtector,
            CancellationToken ct) =>
        {
            var cfg = await configStore.LoadAsync(ct).ConfigureAwait(false);
            var plainKey = secretProtector.Unprotect(cfg.NikSms.EncryptedApiKey);
            return Results.Ok(SettingsRedactionHelper.ToRedacted(cfg, plainKey, !string.IsNullOrWhiteSpace(cfg.Database.EncryptedConnectionString)));
        });

        admin.MapPut("/settings", async (
            UpdateSettingsRequest request,
            IConfigStore configStore,
            ISecretProtector secretProtector,
            ConnectorRuntimeContext runtimeContext,
            IAdaptiveRateLimiter rateLimiter,
            CancellationToken ct) =>
        {
            var current = await configStore.LoadAsync(ct).ConfigureAwait(false);
            var targetSchema = request.SchemaName ?? current.Database.SchemaName;
            var targetTable = request.TableName ?? current.Database.TableName;

            if (!SetupEndpoints.TryValidateTableAndSchema(targetSchema, targetTable, out var validSchema, out var validTable, out var err))
                return Results.BadRequest(new { error = err });

            var saved = await configStore.UpdateAsync(c =>
            {
                if (!string.IsNullOrWhiteSpace(request.UiLanguage))
                    c.UiLanguage = SetupEndpoints.NormalizeLanguage(request.UiLanguage);
                if (request.AdminUsername is not null)
                    c.AdminUsername = request.AdminUsername.Trim();

                if (!string.IsNullOrWhiteSpace(request.ApiBaseUrl))
                    c.NikSms.ApiBaseUrl = request.ApiBaseUrl.Trim();
                if (!string.IsNullOrWhiteSpace(request.ApiKey))
                    c.NikSms.EncryptedApiKey = secretProtector.Protect(request.ApiKey.Trim());
                if (request.DefaultSenderNumber is not null)
                    c.NikSms.DefaultSenderNumber = request.DefaultSenderNumber.Trim();
                if (request.OmitSenderNumberWhenEmpty.HasValue)
                    c.NikSms.OmitSenderNumberWhenEmpty = request.OmitSenderNumberWhenEmpty.Value;

                if (request.Engine.HasValue)
                    c.Database.Engine = request.Engine.Value;
                if (!string.IsNullOrWhiteSpace(request.ConnectionString))
                    c.Database.EncryptedConnectionString = secretProtector.Protect(request.ConnectionString.Trim());
                c.Database.SchemaName = validSchema ?? string.Empty;
                c.Database.TableName = validTable;

                if (request.Workers is not null)
                    c.Workers = request.Workers;

                return c;
            }, ct).ConfigureAwait(false);

            rateLimiter.UpdateLimits(saved.Workers);
            runtimeContext.Invalidate();

            var plainKey = secretProtector.Unprotect(saved.NikSms.EncryptedApiKey);
            return Results.Ok(SettingsRedactionHelper.ToRedacted(saved, plainKey, !string.IsNullOrWhiteSpace(saved.Database.EncryptedConnectionString)));
        });

        admin.MapGet("/logs", (int? maxCount, LogLevel? minLevel, ILiveLogStore logStore) =>
        {
            var count = Math.Clamp(maxCount ?? 200, 1, 2_000);
            var level = minLevel ?? LogLevel.Information;
            return Results.Ok(logStore.GetRecent(count, level));
        });

        admin.MapGet("/diagnostics/export", async (
            IConfigStore configStore,
            ISecretProtector secretProtector,
            ConnectorRuntimeContext runtimeContext,
            DbDialectFactory dialectFactory,
            AccountCircuitBreaker circuitBreaker,
            WorkerOrchestrator orchestrator,
            IAdaptiveRateLimiter rateLimiter,
            RuntimeMetricsTracker metrics,
            ILiveLogStore logStore,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            var cfg = await configStore.LoadAsync(ct).ConfigureAwait(false);
            var plainKey = secretProtector.Unprotect(cfg.NikSms.EncryptedApiKey);
            var dashboard = await DashboardAndWorkerEndpoints.BuildDashboardSnapshotAsync(
                configStore, runtimeContext, dialectFactory, circuitBreaker, orchestrator, rateLimiter, metrics, ct)
                .ConfigureAwait(false);

            var payload = new
            {
                exportedAtUtc = DateTimeOffset.UtcNow,
                product = "NikSms Connector",
                settings = SettingsRedactionHelper.ToRedacted(cfg, plainKey, !string.IsNullOrWhiteSpace(cfg.Database.EncryptedConnectionString)),
                dashboard,
                recentLogs = logStore.GetRecent(300, LogLevel.Trace)
            };

            httpContext.Response.Headers["Content-Disposition"] = "attachment; filename=\"niksms-connector-diagnostics.json\"";
            return Results.Json(payload, SseJsonOptions);
        });

        admin.MapGet("/events", async (
            HttpContext httpContext,
            IConfigStore configStore,
            ConnectorRuntimeContext runtimeContext,
            DbDialectFactory dialectFactory,
            AccountCircuitBreaker circuitBreaker,
            WorkerOrchestrator orchestrator,
            IAdaptiveRateLimiter rateLimiter,
            RuntimeMetricsTracker metrics,
            ILiveLogStore logStore,
            CancellationToken ct) =>
        {
            httpContext.Response.Headers["Content-Type"] = "text/event-stream; charset=utf-8";
            httpContext.Response.Headers["Cache-Control"] = "no-cache";
            httpContext.Response.Headers["Connection"] = "keep-alive";

            using var writeLock = new SemaphoreSlim(1, 1);

            async Task SendFrameAsync(string eventName, object data)
            {
                var json = JsonSerializer.Serialize(data, SseJsonOptions);
                await writeLock.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    await httpContext.Response.WriteAsync($"event: {eventName}\ndata: {json}\n\n", ct).ConfigureAwait(false);
                    await httpContext.Response.Body.FlushAsync(ct).ConfigureAwait(false);
                }
                finally
                {
                    writeLock.Release();
                }
            }

            var initialSnapshot = await DashboardAndWorkerEndpoints.BuildDashboardSnapshotAsync(
                configStore, runtimeContext, dialectFactory, circuitBreaker, orchestrator, rateLimiter, metrics, ct)
                .ConfigureAwait(false);
            await SendFrameAsync("snapshot", initialSnapshot).ConfigureAwait(false);

            var logPumpTask = Task.Run(async () =>
            {
                await foreach (var log in logStore.SubscribeAsync(ct).ConfigureAwait(false))
                {
                    await SendFrameAsync("log", log).ConfigureAwait(false);
                }
            }, ct);

            var snapshotPumpTask = Task.Run(async () =>
            {
                using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
                while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
                {
                    var snap = await DashboardAndWorkerEndpoints.BuildDashboardSnapshotAsync(
                        configStore, runtimeContext, dialectFactory, circuitBreaker, orchestrator, rateLimiter, metrics, ct)
                        .ConfigureAwait(false);
                    await SendFrameAsync("snapshot", snap).ConfigureAwait(false);
                }
            }, ct);

            try
            {
                await Task.WhenAll(logPumpTask, snapshotPumpTask).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // Client disconnected normally.
            }
        });

        return app;
    }
}
