[CmdletBinding()]
param(
    [string]$Version = "latest",
    [string]$BindUrl = "http://127.0.0.1:5080",
    [string]$InstallDir = "C:\Program Files\NikSmsConnector",
    [string]$DataDir = "C:\ProgramData\NikSmsConnector",
    [string]$ServiceName = "NikSmsConnector",
    [string]$BaseUrl = $(if ($env:NIKSMS_BASE_URL) { $env:NIKSMS_BASE_URL } else { "https://webservice.niksms.com/connector" }),
    [switch]$Uninstall,
    [switch]$PurgeData,
    [switch]$NoBrowser
)

$ErrorActionPreference = "Stop"

$currentPrincipal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $currentPrincipal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "Please run PowerShell as Administrator (Run as Administrator) before running this installer."
}

$BaseUrl = $BaseUrl.TrimEnd('/')

try {
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12 -bor [Net.SecurityProtocolType]::Tls13
}
catch {
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
}

if ($Uninstall) {
    Write-Host "==> Uninstalling Windows Service '$ServiceName'..." -ForegroundColor Yellow
    $existing = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
    if ($null -ne $existing) {
        if ($existing.Status -ne [System.ServiceProcess.ServiceControllerStatus]::Stopped) {
            Stop-Service -Name $ServiceName -Force
            $existing.WaitForStatus([System.ServiceProcess.ServiceControllerStatus]::Stopped, [TimeSpan]::FromSeconds(20))
        }
        & sc.exe delete $ServiceName | Out-Null
        if ($LASTEXITCODE -ne 0) {
            throw "sc.exe delete failed with exit code $LASTEXITCODE"
        }
    }

    if (Test-Path $InstallDir) {
        Remove-Item -Path $InstallDir -Recurse -Force
    }

    if ($PurgeData -and (Test-Path $DataDir)) {
        Remove-Item -Path $DataDir -Recurse -Force
        Write-Host "==> Removed data directory '$DataDir'." -ForegroundColor Yellow
    }
    elseif (Test-Path $DataDir) {
        Write-Host "==> Data directory preserved at '$DataDir' (pass -PurgeData to remove)." -ForegroundColor Cyan
    }

    Write-Host "==> Uninstall complete." -ForegroundColor Green
    return
}

if ($Version -eq "latest") {
    Write-Host "==> Checking latest version from $BaseUrl/latest.json..." -ForegroundColor Cyan
    $latest = Invoke-RestMethod -Uri "$BaseUrl/latest.json" -UseBasicParsing
    $Version = [string]$latest.version
    if ([string]::IsNullOrWhiteSpace($Version)) {
        throw "Failed to resolve version from $BaseUrl/latest.json"
    }
}

$Version = $Version.TrimStart('v')
$archiveName = "niksms-connector-win-x64.zip"
$releaseUrl = "$BaseUrl/releases/v$Version"
$tempDir = Join-Path ([System.IO.Path]::GetTempPath()) ("niksms-connector-install-" + [Guid]::NewGuid().ToString("N"))

try {
    New-Item -ItemType Directory -Force -Path $tempDir | Out-Null
    $archivePath = Join-Path $tempDir $archiveName
    $sumsPath = Join-Path $tempDir "SHA256SUMS.txt"

    Write-Host "==> Downloading NikSms Connector v$Version (win-x64)..." -ForegroundColor Cyan
    Invoke-WebRequest -Uri "$releaseUrl/$archiveName" -OutFile $archivePath -UseBasicParsing
    Invoke-WebRequest -Uri "$releaseUrl/SHA256SUMS.txt" -OutFile $sumsPath -UseBasicParsing

    $sumLine = Get-Content -Path $sumsPath | Where-Object { $_ -match "\s$([regex]::Escape($archiveName))$" } | Select-Object -First 1
    if (-not $sumLine) {
        throw "Checksum entry for '$archiveName' not found in SHA256SUMS.txt."
    }
    $expectedHash = ($sumLine -split '\s+')[0].Trim().ToLowerInvariant()
    $actualHash = (Get-FileHash -Path $archivePath -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($expectedHash -ne $actualHash) {
        throw "SHA256 verification failed for '$archiveName'. Expected '$expectedHash', got '$actualHash'."
    }
    Write-Host "==> SHA256 checksum verified." -ForegroundColor Green

    $extractDir = Join-Path $tempDir "extract"
    Expand-Archive -Path $archivePath -DestinationPath $extractDir -Force

    $innerInstaller = Join-Path $extractDir "install-windows.ps1"
    if (-not (Test-Path $innerInstaller)) {
        throw "install-windows.ps1 not found inside $archiveName."
    }

    $innerParams = @{
        InstallDir  = $InstallDir
        DataDir     = $DataDir
        BindUrl     = $BindUrl
        ServiceName = $ServiceName
    }
    $innerSupportsNoBrowser = (Get-Command $innerInstaller).Parameters.ContainsKey('NoBrowser')
    if ($innerSupportsNoBrowser -and $NoBrowser) {
        $innerParams['NoBrowser'] = $true
    }

    & $innerInstaller @innerParams

    if (-not $innerSupportsNoBrowser -and -not $NoBrowser -and [Environment]::UserInteractive) {
        $panelUrl = $BindUrl -replace '^(https?://)(0\.0\.0\.0|\*|\[::\]|::)(?=[:/]|$)', '${1}127.0.0.1'
        $healthUrl = "$($panelUrl.TrimEnd('/'))/healthz"
        try {
            $resp = Invoke-WebRequest -Uri $healthUrl -UseBasicParsing -TimeoutSec 2
            if ($resp.StatusCode -eq 200) {
                Start-Process $panelUrl | Out-Null
            }
        }
        catch {
            Write-Warning "Could not open browser automatically. Please open $panelUrl manually."
        }
    }
}
finally {
    if (Test-Path $tempDir) {
        Remove-Item -Path $tempDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
