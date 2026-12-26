using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http.Json;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Hosting.WindowsServices;
using NikSms.Connector.Host.Api;

namespace NikSms.Connector.Host.Services;

public sealed class SelfUpdateService(
    string currentVersion,
    string dataDirectory,
    IHttpClientFactory httpClientFactory,
    ILogger<SelfUpdateService> logger)
{
    private const string DefaultUpdateBaseUrl = "https://webservice.niksms.com/connector";
    private const string WindowsServiceName = "NikSmsConnector";
    private const string LinuxServiceName = "niksms-connector";

    private readonly string _updateBaseUrl = (
        Environment.GetEnvironmentVariable("NIKSMS_CONNECTOR_UPDATE_BASE_URL")
        ?? Environment.GetEnvironmentVariable("NIKSMS_BASE_URL")
        ?? DefaultUpdateBaseUrl).TrimEnd('/');

    private readonly SemaphoreSlim _updateLock = new(1, 1);

    private sealed record LatestManifest(string? Version, string? ReleasedAtUtc, string? BasePath);

    public async Task<UpdateCheckResponse> CheckForUpdateAsync(CancellationToken ct = default)
    {
        var (runtimeMode, rid, canAutoUpdate) = DetectRuntime();
        try
        {
            var client = httpClientFactory.CreateClient("SelfUpdate");
            var manifest = await client.GetFromJsonAsync<LatestManifest>(
                $"{_updateBaseUrl}/latest.json",
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true },
                ct).ConfigureAwait(false);

            var latestRaw = manifest?.Version?.Trim().TrimStart('v');
            if (string.IsNullOrWhiteSpace(latestRaw))
            {
                return new UpdateCheckResponse(
                    currentVersion,
                    null,
                    false,
                    canAutoUpdate,
                    runtimeMode,
                    rid,
                    null,
                    "Failed to resolve latest version from update manifest.");
            }

            var updateAvailable = IsNewerVersion(latestRaw, currentVersion);
            var releaseUrl = $"{_updateBaseUrl}/releases/v{latestRaw}";

            return new UpdateCheckResponse(
                currentVersion,
                latestRaw,
                updateAvailable,
                canAutoUpdate,
                runtimeMode,
                rid,
                releaseUrl,
                null);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to check for NikSms Connector updates from {BaseUrl}", _updateBaseUrl);
            return new UpdateCheckResponse(
                currentVersion,
                null,
                false,
                canAutoUpdate,
                runtimeMode,
                rid,
                null,
                ex.Message);
        }
    }

    public async Task<UpdateApplyResponse> ApplyUpdateAsync(CancellationToken ct = default)
    {
        if (!await _updateLock.WaitAsync(0, ct).ConfigureAwait(false))
        {
            return new UpdateApplyResponse(false, currentVersion, "An update is already in progress.");
        }

        try
        {
            var check = await CheckForUpdateAsync(ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(check.ErrorMessage))
                return new UpdateApplyResponse(false, currentVersion, check.ErrorMessage);

            if (!check.UpdateAvailable || string.IsNullOrWhiteSpace(check.LatestVersion))
                return new UpdateApplyResponse(false, currentVersion, "Already running the latest version.");

            if (!check.CanAutoUpdate || string.IsNullOrWhiteSpace(check.RuntimeIdentifier))
            {
                return new UpdateApplyResponse(
                    false,
                    check.LatestVersion,
                    $"Automatic in-place update is not supported in '{check.RuntimeMode}' mode. Please update manually.");
            }

            var targetVersion = check.LatestVersion;
            var rid = check.RuntimeIdentifier;
            var isWindows = OperatingSystem.IsWindows();
            var archiveName = isWindows ? $"niksms-connector-{rid}.zip" : $"niksms-connector-{rid}.tar.gz";
            var releaseUrl = $"{_updateBaseUrl}/releases/v{targetVersion}";

            var updatesRoot = Path.Combine(dataDirectory, "updates");
            var workDir = Path.Combine(updatesRoot, $"v{targetVersion}-{Guid.NewGuid():N}");
            Directory.CreateDirectory(workDir);

            var archivePath = Path.Combine(workDir, archiveName);
            var sumsPath = Path.Combine(workDir, "SHA256SUMS.txt");
            var extractDir = Path.Combine(workDir, "extract");

            var client = httpClientFactory.CreateClient("SelfUpdate");
            logger.LogInformation("Downloading NikSms Connector v{Version} ({Rid})...", targetVersion, rid);

            await DownloadFileAsync(client, $"{releaseUrl}/{archiveName}", archivePath, ct).ConfigureAwait(false);
            await DownloadFileAsync(client, $"{releaseUrl}/SHA256SUMS.txt", sumsPath, ct).ConfigureAwait(false);

            await VerifyChecksumAsync(archivePath, sumsPath, archiveName, ct).ConfigureAwait(false);
            logger.LogInformation("SHA256 checksum verified for {ArchiveName}.", archiveName);

            Directory.CreateDirectory(extractDir);
            if (isWindows)
            {
                ZipFile.ExtractToDirectory(archivePath, extractDir, overwriteFiles: true);
                var newExe = Path.Combine(extractDir, "niksms-connector.exe");
                if (!File.Exists(newExe))
                    return new UpdateApplyResponse(false, targetVersion, "Downloaded archive does not contain niksms-connector.exe.");

                LaunchWindowsUpdaterScript(workDir, newExe, targetVersion);
            }
            else
            {
                await ExtractTarGzAsync(archivePath, extractDir, ct).ConfigureAwait(false);
                var newBin = Path.Combine(extractDir, "niksms-connector");
                if (!File.Exists(newBin))
                    return new UpdateApplyResponse(false, targetVersion, "Downloaded archive does not contain niksms-connector binary.");

                LaunchLinuxUpdaterScript(workDir, newBin, targetVersion);
            }

            logger.LogWarning("Self-update helper launched for v{Version}. Service will restart shortly.", targetVersion);
            return new UpdateApplyResponse(true, targetVersion, $"Update to v{targetVersion} verified and started. The service will restart shortly.");
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Self-update failed.");
            return new UpdateApplyResponse(false, currentVersion, ex.Message);
        }
        finally
        {
            _updateLock.Release();
        }
    }

    private void LaunchWindowsUpdaterScript(string workDir, string newExePath, string targetVersion)
    {
        var currentExe = Path.Combine(AppContext.BaseDirectory, "niksms-connector.exe");
        var backupExe = currentExe + ".bak";
        var scriptPath = Path.Combine(workDir, "apply-update.ps1");
        var logPath = Path.Combine(dataDirectory, "logs", "self-update.log");
        Directory.CreateDirectory(Path.GetDirectoryName(logPath)!);

        var healthUrl = ResolveLocalHealthUrl();
        var script = $$"""
$ErrorActionPreference = 'Stop'
$log = '{{EscapePs(logPath)}}'
function Log($msg) { Add-Content -Path $log -Value ("[" + (Get-Date -Format 's') + "] " + $msg) }
try {
    Log "Starting update to v{{targetVersion}}"
    Start-Sleep -Seconds 2
    $svc = Get-Service -Name '{{WindowsServiceName}}' -ErrorAction Stop
    if ($svc.Status -ne 'Stopped') {
        Log "Stopping service {{WindowsServiceName}}"
        Stop-Service -Name '{{WindowsServiceName}}' -Force
        $svc.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(30))
    }
    if (Test-Path '{{EscapePs(currentExe)}}') {
        Copy-Item -Path '{{EscapePs(currentExe)}}' -Destination '{{EscapePs(backupExe)}}' -Force
    }
    Copy-Item -Path '{{EscapePs(newExePath)}}' -Destination '{{EscapePs(currentExe)}}' -Force
    Log "Binary replaced. Starting service {{WindowsServiceName}}"
    Start-Service -Name '{{WindowsServiceName}}'
    $healthy = $false
    for ($i = 0; $i -lt 30; $i++) {
        try {
            $r = Invoke-WebRequest -Uri '{{EscapePs(healthUrl)}}' -UseBasicParsing -TimeoutSec 2
            if ($r.StatusCode -eq 200) { $healthy = $true; break }
        } catch { Start-Sleep -Seconds 1 }
    }
    if (-not $healthy) {
        Log "Health check failed. Rolling back..."
        Stop-Service -Name '{{WindowsServiceName}}' -Force -ErrorAction SilentlyContinue
        Start-Sleep -Seconds 2
        if (Test-Path '{{EscapePs(backupExe)}}') {
            Copy-Item -Path '{{EscapePs(backupExe)}}' -Destination '{{EscapePs(currentExe)}}' -Force
        }
        Start-Service -Name '{{WindowsServiceName}}'
        Log "Rollback complete."
    } else {
        Log "Update to v{{targetVersion}} succeeded and service is healthy."
        Remove-Item -Path '{{EscapePs(backupExe)}}' -Force -ErrorAction SilentlyContinue
    }
} catch {
    Log ("ERROR: " + $_.Exception.Message)
} finally {
    Remove-Item -Path '{{EscapePs(workDir)}}' -Recurse -Force -ErrorAction SilentlyContinue
}
""";

        File.WriteAllText(scriptPath, script, new UTF8Encoding(false));

        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{scriptPath}\"",
            UseShellExecute = false,
            CreateNoWindow = true
        };
        Process.Start(psi);
    }

    private void LaunchLinuxUpdaterScript(string workDir, string newBinPath, string targetVersion)
    {
        var currentBin = Path.Combine(AppContext.BaseDirectory, "niksms-connector");
        var backupBin = currentBin + ".bak";
        var scriptPath = Path.Combine(workDir, "apply-update.sh");
        var logPath = Path.Combine(dataDirectory, "logs", "self-update.log");
        Directory.CreateDirectory(Path.GetDirectoryName(logPath)!);
        var healthUrl = ResolveLocalHealthUrl();

        var script = $$"""
#!/usr/bin/env bash
set -euo pipefail
LOG="{{logPath}}"
log() { echo "[$(date -Is)] $*" >> "$LOG"; }
cleanup() { rm -rf "{{workDir}}"; }
trap cleanup EXIT

log "Starting update to v{{targetVersion}}"
sleep 2
chmod +x "{{newBinPath}}"
if [ -f "{{currentBin}}" ]; then
  cp -f "{{currentBin}}" "{{backupBin}}"
fi
install -m 0755 "{{newBinPath}}" "{{currentBin}}.new"
mv -f "{{currentBin}}.new" "{{currentBin}}"

if command -v systemctl >/dev/null 2>&1; then
  systemctl restart "{{LinuxServiceName}}"
fi

HEALTHY=0
for i in $(seq 1 30); do
  if curl -fsS "{{healthUrl}}" >/dev/null 2>&1; then
    HEALTHY=1
    break
  fi
  sleep 1
done

if [ "$HEALTHY" -ne 1 ]; then
  log "Health check failed. Rolling back..."
  if [ -f "{{backupBin}}" ]; then
    mv -f "{{backupBin}}" "{{currentBin}}"
    command -v systemctl >/dev/null 2>&1 && systemctl restart "{{LinuxServiceName}}" || true
  fi
  log "Rollback complete."
else
  log "Update to v{{targetVersion}} succeeded and service is healthy."
  rm -f "{{backupBin}}"
fi
""";

        File.WriteAllText(scriptPath, script, new UTF8Encoding(false));
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(scriptPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        var psi = new ProcessStartInfo
        {
            FileName = "/bin/bash",
            Arguments = $"\"{scriptPath}\"",
            UseShellExecute = false,
            CreateNoWindow = true
        };
        Process.Start(psi);
    }

    private static (string RuntimeMode, string? Rid, bool CanAutoUpdate) DetectRuntime()
    {
        if (string.Equals(Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER"), "true", StringComparison.OrdinalIgnoreCase)
            || File.Exists("/.dockerenv"))
        {
            return ("docker", null, false);
        }

        if (OperatingSystem.IsWindows())
        {
            var rid = RuntimeInformation.ProcessArchitecture == Architecture.X64 ? "win-x64" : null;
            var isService = WindowsServiceHelpers.IsWindowsService();
            return (isService ? "windows-service" : "standalone-windows", rid, isService && rid is not null);
        }

        if (OperatingSystem.IsLinux())
        {
            var rid = RuntimeInformation.ProcessArchitecture switch
            {
                Architecture.X64 => "linux-x64",
                Architecture.Arm64 => "linux-arm64",
                _ => null
            };
            var hasSystemd = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("INVOCATION_ID"));
            return (hasSystemd ? "linux-systemd" : "standalone-linux", rid, hasSystemd && rid is not null);
        }

        return ("unsupported", null, false);
    }

    private static bool IsNewerVersion(string candidate, string current)
    {
        if (Version.TryParse(candidate.TrimStart('v'), out var c) &&
            Version.TryParse(current.TrimStart('v'), out var cur))
        {
            return c > cur;
        }
        return !string.Equals(candidate.TrimStart('v'), current.TrimStart('v'), StringComparison.OrdinalIgnoreCase);
    }

    private static async Task DownloadFileAsync(HttpClient client, string url, string destination, CancellationToken ct)
    {
        using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var target = File.Create(destination);
        await source.CopyToAsync(target, ct).ConfigureAwait(false);
    }

    private static async Task VerifyChecksumAsync(string archivePath, string sumsPath, string archiveName, CancellationToken ct)
    {
        var lines = await File.ReadAllLinesAsync(sumsPath, ct).ConfigureAwait(false);
        string? expected = null;
        foreach (var line in lines)
        {
            var parts = line.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && string.Equals(parts[^1], archiveName, StringComparison.OrdinalIgnoreCase))
            {
                expected = parts[0].ToLowerInvariant();
                break;
            }
        }

        if (string.IsNullOrWhiteSpace(expected))
            throw new InvalidOperationException($"Checksum entry for '{archiveName}' not found in SHA256SUMS.txt.");

        await using var stream = File.OpenRead(archivePath);
        var actual = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false));
        if (!string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"SHA256 verification failed for '{archiveName}'. Expected '{expected}', got '{actual}'.");
    }

    private static async Task ExtractTarGzAsync(string archivePath, string extractDir, CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "tar",
            Arguments = $"-xzf \"{archivePath}\" -C \"{extractDir}\"",
            UseShellExecute = false,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start tar.");
        await proc.WaitForExitAsync(ct).ConfigureAwait(false);
        if (proc.ExitCode != 0)
        {
            var err = await proc.StandardError.ReadToEndAsync(ct).ConfigureAwait(false);
            throw new InvalidOperationException($"tar failed ({proc.ExitCode}): {err}");
        }
    }

    private static string ResolveLocalHealthUrl()
    {
        var urls = Environment.GetEnvironmentVariable("ASPNETCORE_URLS");
        if (!string.IsNullOrWhiteSpace(urls))
        {
            var first = urls.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(first))
            {
                first = first
                    .Replace("://0.0.0.0", "://127.0.0.1", StringComparison.OrdinalIgnoreCase)
                    .Replace("://*", "://127.0.0.1", StringComparison.OrdinalIgnoreCase)
                    .Replace("://[::]", "://127.0.0.1", StringComparison.OrdinalIgnoreCase);
                return $"{first.TrimEnd('/')}/healthz";
            }
        }
        return "http://127.0.0.1:5080/healthz";
    }

    private static string EscapePs(string s) => s.Replace("'", "''");
}
