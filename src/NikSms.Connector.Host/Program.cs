using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting.WindowsServices;
using Microsoft.Extensions.Logging;
using NikSms.Connector.Core.Configuration;
using NikSms.Connector.Core.Logging;
using NikSms.Connector.Core.Security;
using NikSms.Connector.Data.Dialects;
using NikSms.Connector.Data.Repositories;
using NikSms.Connector.Host.Api;
using NikSms.Connector.Host.Security;
using NikSms.Connector.Host.Services;
using NikSms.Connector.Host.Workers;
using NikSms.Connector.Host.Workers.Orchestration;
using NikSms.Connector.Host.Workers.Processors;
using NikSms.Connector.NikSmsClient.Abstractions;
using NikSms.Connector.NikSmsClient.Client;
using NikSms.Connector.NikSmsClient.RateLimiting;
using NikSms.Connector.NikSmsClient.Resilience;

var appVersion = typeof(Program).Assembly
    .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
    ?? typeof(Program).Assembly.GetName().Version?.ToString()
    ?? "1.0.0";
var plusIdx = appVersion.IndexOf('+');
if (plusIdx >= 0)
    appVersion = appVersion[..plusIdx];

if (args.Any(a => string.Equals(a, "--version", StringComparison.OrdinalIgnoreCase)
               || string.Equals(a, "-v", StringComparison.OrdinalIgnoreCase)))
{
    Console.WriteLine($"NikSms Connector {appVersion}");
    return;
}

var isWindowsService = OperatingSystem.IsWindows() && WindowsServiceHelpers.IsWindowsService();

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = isWindowsService ? AppContext.BaseDirectory : null
});

builder.Host.UseWindowsService(options => options.ServiceName = "NikSmsConnector");
builder.Host.UseSystemd();

var dataDirectory = Environment.GetEnvironmentVariable("NIKSMS_CONNECTOR_DATA_DIR");
if (string.IsNullOrWhiteSpace(dataDirectory))
    dataDirectory = builder.Configuration["data-dir"];
if (string.IsNullOrWhiteSpace(dataDirectory))
{
    dataDirectory = isWindowsService
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "NikSmsConnector")
        : Path.Combine(AppContext.BaseDirectory, "data");
}
dataDirectory = Path.GetFullPath(dataDirectory);
Directory.CreateDirectory(dataDirectory);

if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ASPNETCORE_URLS")) &&
    string.IsNullOrWhiteSpace(builder.Configuration["urls"]))
{
    builder.WebHost.UseUrls("http://0.0.0.0:5080");
}

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

builder.Services.AddSingleton<ISecretProtector>(_ => new AesGcmSecretProtector(dataDirectory));
builder.Services.AddSingleton<IConfigStore>(_ => new JsonFileConfigStore(dataDirectory));
builder.Services.AddSingleton<ILiveLogStore, InMemoryLogRingBuffer>();
builder.Services.AddSingleton<ILoggerProvider>(sp =>
    new ConnectorLoggerProvider(sp.GetRequiredService<ILiveLogStore>(), Path.Combine(dataDirectory, "logs")));
builder.Services.AddSingleton<DbDialectFactory>();
builder.Services.AddSingleton<IOutboxRepositoryFactory, OutboxRepositoryFactory>();
builder.Services.AddSingleton<IAdaptiveRateLimiter>(_ => new AdaptiveRateLimiter());
builder.Services.AddSingleton<AccountCircuitBreaker>();
builder.Services.AddHttpClient<INikSmsApiClient, NikSmsApiClient>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(30);
});

builder.Services.AddHttpClient("SelfUpdate", client =>
{
    client.Timeout = TimeSpan.FromMinutes(3);
});
builder.Services.AddSingleton<AdminSessionService>();
builder.Services.AddSingleton<PasswordRecoveryService>(sp => new PasswordRecoveryService(
    dataDirectory,
    sp.GetRequiredService<IConfigStore>(),
    sp.GetRequiredService<ISecretProtector>(),
    sp.GetRequiredService<INikSmsApiClient>(),
    sp.GetRequiredService<AdminSessionService>(),
    sp.GetRequiredService<ILogger<PasswordRecoveryService>>()));
builder.Services.AddSingleton<SelfUpdateService>(sp => new SelfUpdateService(
    appVersion,
    dataDirectory,
    sp.GetRequiredService<IHttpClientFactory>(),
    sp.GetRequiredService<ILogger<SelfUpdateService>>()));
builder.Services.AddSingleton<WorkerOrchestrator>();
builder.Services.AddSingleton<RuntimeMetricsTracker>();
builder.Services.AddSingleton<ConnectorRuntimeContext>();
builder.Services.AddSingleton<OtpSendProcessor>();
builder.Services.AddSingleton<BulkSendProcessor>();
builder.Services.AddSingleton<LeaseRecoveryProcessor>();
builder.Services.AddSingleton<DeliverySyncProcessor>();
builder.Services.AddHostedService<ConnectorWorkersHostedService>();

var app = builder.Build();

var embeddedWwwRoot = new ManifestEmbeddedFileProvider(typeof(Program).Assembly, "wwwroot");
app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = embeddedWwwRoot });
app.UseStaticFiles(new StaticFileOptions { FileProvider = embeddedWwwRoot });

app.MapGet("/healthz", async (IConfigStore configStore, CancellationToken cancellationToken) =>
{
    var config = await configStore.LoadAsync(cancellationToken);
    return Results.Ok(new
    {
        status = "ok",
        product = "NikSms Connector",
        version = appVersion,
        setupCompleted = config.IsSetupCompleted
    });
});

app.MapAuthEndpoints();
app.MapSetupEndpoints();
app.MapDashboardAndWorkerEndpoints();
app.MapMessagesAndDiagnosticsEndpoints();
app.MapSystemUpdateEndpoints();

app.MapFallback(async (HttpContext httpContext) =>
{
    if (httpContext.Request.Path.StartsWithSegments("/api") ||
        httpContext.Request.Path.StartsWithSegments("/healthz"))
    {
        return Results.NotFound();
    }

    var file = embeddedWwwRoot.GetFileInfo("index.html");
    if (!file.Exists)
        return Results.NotFound();

    await using var stream = file.CreateReadStream();
    using var reader = new StreamReader(stream);
    var html = await reader.ReadToEndAsync(httpContext.RequestAborted).ConfigureAwait(false);
    return Results.Content(html, "text/html; charset=utf-8");
});

app.Run();

public partial class Program;
