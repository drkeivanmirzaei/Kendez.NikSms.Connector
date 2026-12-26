using NikSms.Connector.Core.Configuration;
using NikSms.Connector.Core.Enums;
using NikSms.Connector.Core.Security;
using NikSms.Connector.Data.Dialects;
using NikSms.Connector.Data.Repositories;
using NikSms.Connector.Data.Sql;
using NikSms.Connector.Host.Security;
using NikSms.Connector.Host.Workers.Orchestration;
using NikSms.Connector.NikSmsClient.Abstractions;
using NikSms.Connector.NikSmsClient.RateLimiting;
using NikSms.Connector.NikSmsClient.Resilience;

namespace NikSms.Connector.Host.Api;

public static class SetupEndpoints
{
    public static IEndpointRouteBuilder MapSetupEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/setup");

        group.MapPost("/init-admin", async (
            InitAdminRequest request,
            HttpContext httpContext,
            IConfigStore configStore,
            AdminSessionService sessionService,
            CancellationToken ct) =>
        {
            var existing = await configStore.LoadAsync(ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(existing.AdminPasswordHash))
            {
                return Results.Conflict(new { error = "Admin password is already initialized." });
            }

            if (request is null || string.IsNullOrWhiteSpace(request.Password) || request.Password.Length < 6)
            {
                return Results.BadRequest(new { error = "Password must be at least 6 characters." });
            }

            var lang = NormalizeLanguage(request.UiLanguage);
            await configStore.UpdateAsync(c =>
            {
                c.AdminPasswordHash = PasswordHasher.Hash(request.Password);
                c.UiLanguage = lang;
                if (!string.IsNullOrWhiteSpace(request.AdminUsername))
                    c.AdminUsername = request.AdminUsername.Trim();
                return c;
            }, ct).ConfigureAwait(false);

            var token = sessionService.CreateSession();
            AdminSessionService.AppendSessionCookie(httpContext.Response, httpContext.Request, token);

            return Results.Ok(new AuthStatusResponse(true, true, existing.IsSetupCompleted, lang));
        });

        var authedSetup = group.MapGroup(string.Empty).AddEndpointFilter(new AdminAuthEndpointFilter());

        authedSetup.MapPost("/test-niksms", async (
            TestNikSmsRequest request,
            IConfigStore configStore,
            ISecretProtector secretProtector,
            INikSmsApiClient apiClient,
            RuntimeMetricsTracker metrics,
            CancellationToken ct) =>
        {
            var cfg = await configStore.LoadAsync(ct).ConfigureAwait(false);
            var baseUrl = string.IsNullOrWhiteSpace(request.ApiBaseUrl) ? cfg.NikSms.ApiBaseUrl : request.ApiBaseUrl.Trim();
            var apiKey = !string.IsNullOrWhiteSpace(request.ApiKey)
                ? request.ApiKey.Trim()
                : secretProtector.Unprotect(cfg.NikSms.EncryptedApiKey);

            if (string.IsNullOrWhiteSpace(apiKey))
                return Results.BadRequest(new { error = "ApiKey is required." });

            var credit = await apiClient.GetCreditAsync(baseUrl, apiKey, ct).ConfigureAwait(false);
            if (!credit.IsSuccess || credit.Data is null)
            {
                return Results.Ok(new TestNikSmsResponse(
                    false,
                    null,
                    null,
                    null,
                    credit.ErrorCode ?? credit.BlockType.ToString(),
                    credit.ErrorMessage ?? "Failed to authenticate with NikSms API."));
            }

            var expire = await apiClient.GetPanelExpireDateAsync(baseUrl, apiKey, ct).ConfigureAwait(false);
            var expiresAt = expire.IsSuccess ? expire.Data?.ExpiresAt : null;
            metrics.UpdatePanelInfo(credit.Data.Balance, expiresAt);

            return Results.Ok(new TestNikSmsResponse(
                true,
                credit.Data.Balance,
                credit.Data.Currency,
                expiresAt,
                null,
                null));
        });

        authedSetup.MapPost("/dba-scripts", (DbTargetRequest request, DbDialectFactory dialectFactory) =>
        {
            if (!TryValidateTableAndSchema(request.SchemaName, request.TableName, out var schema, out var table, out var err))
                return Results.BadRequest(new { error = err });

            string agentUser;
            try
            {
                agentUser = SqlIdentifierGuard.ValidateRequiredIdentifier(
                    string.IsNullOrWhiteSpace(request.AgentUsername) ? "niksms_agent" : request.AgentUsername.Trim(),
                    nameof(request.AgentUsername));
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }

            var dialect = dialectFactory.Resolve(request.Engine);
            return Results.Ok(dialect.GenerateDbaScripts(schema, table, agentUser));
        });

        authedSetup.MapPost("/test-db", async (
            DbTargetRequest request,
            IConfigStore configStore,
            ISecretProtector secretProtector,
            IOutboxRepositoryFactory repoFactory,
            CancellationToken ct) =>
        {
            if (!TryValidateTableAndSchema(request.SchemaName, request.TableName, out var schema, out var table, out var err))
                return Results.BadRequest(new { error = err });

            var connString = await ResolveConnectionStringAsync(request.ConnectionString, configStore, secretProtector, ct)
                .ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(connString))
                return Results.BadRequest(new { error = "Connection string is required." });

            var repo = repoFactory.Create(request.Engine, connString, schema, table);
            var connResult = await repo.TestConnectionAsync(ct).ConfigureAwait(false);
            var permResult = connResult.Success
                ? await repo.VerifyTablePermissionsAsync(ct).ConfigureAwait(false)
                : null;

            return Results.Ok(new TestDbResponse(connResult, permResult));
        });

        authedSetup.MapPost("/create-table", async (
            DbTargetRequest request,
            IConfigStore configStore,
            ISecretProtector secretProtector,
            IOutboxRepositoryFactory repoFactory,
            CancellationToken ct) =>
        {
            if (!TryValidateTableAndSchema(request.SchemaName, request.TableName, out var schema, out var table, out var err))
                return Results.BadRequest(new { error = err });

            var connString = await ResolveConnectionStringAsync(request.ConnectionString, configStore, secretProtector, ct)
                .ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(connString))
                return Results.BadRequest(new { error = "Connection string is required." });

            var repo = repoFactory.Create(request.Engine, connString, schema, table);
            try
            {
                await repo.EnsureTableCreatedAsync(ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                return Results.BadRequest(new { error = $"Failed to create outbox table: {ex.Message}" });
            }

            var permResult = await repo.VerifyTablePermissionsAsync(ct).ConfigureAwait(false);
            return Results.Ok(permResult);
        });

        authedSetup.MapPost("/complete", async (
            CompleteSetupRequest request,
            IConfigStore configStore,
            ISecretProtector secretProtector,
            IOutboxRepositoryFactory repoFactory,
            ConnectorRuntimeContext runtimeContext,
            IAdaptiveRateLimiter rateLimiter,
            AccountCircuitBreaker circuitBreaker,
            WorkerOrchestrator orchestrator,
            ILoggerFactory loggerFactory,
            CancellationToken ct) =>
        {
            if (!TryValidateTableAndSchema(request.SchemaName, request.TableName, out var schema, out var table, out var err))
                return Results.BadRequest(new { error = err });

            var current = await configStore.LoadAsync(ct).ConfigureAwait(false);
            var plainApiKey = !string.IsNullOrWhiteSpace(request.ApiKey)
                ? request.ApiKey.Trim()
                : secretProtector.Unprotect(current.NikSms.EncryptedApiKey);
            var plainConn = !string.IsNullOrWhiteSpace(request.ConnectionString)
                ? request.ConnectionString.Trim()
                : secretProtector.Unprotect(current.Database.EncryptedConnectionString);

            if (string.IsNullOrWhiteSpace(plainApiKey))
                return Results.BadRequest(new { error = "ApiKey is required." });
            if (string.IsNullOrWhiteSpace(plainConn))
                return Results.BadRequest(new { error = "Database connection string is required." });

            var repo = repoFactory.Create(request.Engine, plainConn, schema, table);
            var connResult = await repo.TestConnectionAsync(ct).ConfigureAwait(false);
            if (!connResult.Success)
            {
                return Results.BadRequest(new
                {
                    error = $"Database connection failed: {connResult.ErrorMessage ?? "Unable to connect to database."}"
                });
            }

            var permResult = await repo.VerifyTablePermissionsAsync(ct).ConfigureAwait(false);
            if (!permResult.TableExists)
            {
                return Results.BadRequest(new
                {
                    error = $"Outbox table '{(string.IsNullOrWhiteSpace(schema) ? table : $"{schema}.{table}")}' does not exist in the target database. Create the table first in Step 4."
                });
            }

            if (!permResult.IsReadyForRuntime)
            {
                return Results.BadRequest(new
                {
                    error = permResult.ErrorMessage ?? "Outbox table permissions (SELECT/UPDATE) are not ready for runtime."
                });
            }

            var saved = await configStore.UpdateAsync(c =>
            {
                c.IsSetupCompleted = true;
                c.UiLanguage = NormalizeLanguage(request.UiLanguage);
                c.NikSms.ApiBaseUrl = string.IsNullOrWhiteSpace(request.ApiBaseUrl)
                    ? "https://webservice.niksms.com"
                    : request.ApiBaseUrl.Trim();
                c.NikSms.EncryptedApiKey = secretProtector.Protect(plainApiKey);
                c.NikSms.DefaultSenderNumber = request.DefaultSenderNumber?.Trim() ?? string.Empty;
                c.NikSms.OmitSenderNumberWhenEmpty = request.OmitSenderNumberWhenEmpty;

                c.Database.Engine = request.Engine;
                c.Database.EncryptedConnectionString = secretProtector.Protect(plainConn);
                c.Database.SchemaName = schema ?? string.Empty;
                c.Database.TableName = table;

                if (request.Workers is not null)
                    c.Workers = request.Workers;

                return c;
            }, ct).ConfigureAwait(false);

            rateLimiter.UpdateLimits(saved.Workers);
            runtimeContext.Invalidate();
            circuitBreaker.Reset();
            await orchestrator.StartAllAsync(ct).ConfigureAwait(false);

            loggerFactory.CreateLogger("SetupEndpoints")
                .LogInformation("Connector setup completed for {Engine} table {Table}.", saved.Database.Engine, saved.Database.TableName);

            return Results.Ok(SettingsRedactionHelper.ToRedacted(saved, plainApiKey, !string.IsNullOrEmpty(plainConn)));
        });

        return app;
    }

    internal static string NormalizeLanguage(string? language) =>
        string.Equals(language, "en", StringComparison.OrdinalIgnoreCase) ? "en" : "fa";

    internal static bool TryValidateTableAndSchema(
        string? rawSchema,
        string? rawTable,
        out string? schema,
        out string table,
        out string? error)
    {
        schema = null;
        table = string.Empty;
        error = null;
        try
        {
            schema = SqlIdentifierGuard.ValidateOptionalSchema(rawSchema);
            table = SqlIdentifierGuard.ValidateRequiredIdentifier(
                string.IsNullOrWhiteSpace(rawTable) ? SqlIdentifierGuard.DefaultTableName : rawTable.Trim(),
                "tableName");
            return true;
        }
        catch (ArgumentException ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static async Task<string> ResolveConnectionStringAsync(
        string? provided,
        IConfigStore configStore,
        ISecretProtector protector,
        CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(provided))
            return provided.Trim();

        var cfg = await configStore.LoadAsync(ct).ConfigureAwait(false);
        return protector.Unprotect(cfg.Database.EncryptedConnectionString);
    }
}

internal static class SettingsRedactionHelper
{
    public static RedactedSettingsResponse ToRedacted(
        Core.Models.ConnectorConfig cfg,
        string plainApiKey,
        bool hasConnString)
    {
        var masked = string.IsNullOrEmpty(plainApiKey)
            ? string.Empty
            : plainApiKey.Length <= 8
                ? "****"
                : $"{plainApiKey[..4]}****{plainApiKey[^4..]}";

        return new RedactedSettingsResponse(
            cfg.IsSetupCompleted,
            cfg.UiLanguage,
            cfg.AdminUsername,
            cfg.NikSms.ApiBaseUrl,
            !string.IsNullOrEmpty(plainApiKey),
            masked,
            cfg.NikSms.DefaultSenderNumber,
            cfg.NikSms.OmitSenderNumberWhenEmpty,
            cfg.Database.Engine,
            hasConnString,
            cfg.Database.SchemaName,
            cfg.Database.TableName,
            cfg.Workers);
    }
}
