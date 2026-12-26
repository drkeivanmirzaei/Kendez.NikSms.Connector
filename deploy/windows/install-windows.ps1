#Requires -RunAsAdministrator
[CmdletBinding()]
param(
    [string]$BinaryPath = (Join-Path $PSScriptRoot "niksms-connector.exe"),
    [string]$InstallDir = "C:\Program Files\NikSmsConnector",
    [string]$DataDir = "C:\ProgramData\NikSmsConnector",
    [string]$BindUrl = "http://127.0.0.1:5080",
    [string]$ServiceName = "NikSmsConnector",
    [switch]$NoBrowser
)

$ErrorActionPreference = "Stop"

if (-not (Test-Path $BinaryPath)) {
    throw "Binary not found at '$BinaryPath'. Pass -BinaryPath or place niksms-connector.exe next to this script."
}

$existing = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
if ($null -ne $existing) {
    Write-Host "==> Stopping existing service '$ServiceName' for upgrade..." -ForegroundColor Yellow
    if ($existing.Status -ne [System.ServiceProcess.ServiceControllerStatus]::Stopped) {
        Stop-Service -Name $ServiceName -Force
        $existing.WaitForStatus([System.ServiceProcess.ServiceControllerStatus]::Stopped, [TimeSpan]::FromSeconds(20))
    }
}

New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null
New-Item -ItemType Directory -Force -Path $DataDir | Out-Null

$targetExe = Join-Path $InstallDir "niksms-connector.exe"
Copy-Item -Path $BinaryPath -Destination $targetExe -Force

$binPathArg = "`"$targetExe`""
if ($null -eq $existing) {
    Write-Host "==> Creating Windows Service '$ServiceName'..." -ForegroundColor Cyan
    & sc.exe create $ServiceName binPath= $binPathArg start= auto DisplayName= "NikSms Connector" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "sc.exe create failed with exit code $LASTEXITCODE" }
}
else {
    Write-Host "==> Updating Windows Service '$ServiceName'..." -ForegroundColor Cyan
    & sc.exe config $ServiceName binPath= $binPathArg start= auto DisplayName= "NikSms Connector" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "sc.exe config failed with exit code $LASTEXITCODE" }
}

& sc.exe description $ServiceName "Zero-code Transactional Outbox SMS gateway for NikSms WebService." | Out-Null
& sc.exe failure $ServiceName reset= 86400 actions= restart/5000/restart/15000/restart/60000 | Out-Null

$regPath = "HKLM:\SYSTEM\CurrentControlSet\Services\$ServiceName"
$envVars = [string[]]@(
    "NIKSMS_CONNECTOR_DATA_DIR=$DataDir",
    "ASPNETCORE_URLS=$BindUrl"
)
Set-ItemProperty -Path $regPath -Name "Environment" -Value $envVars -Type MultiString

Write-Host "==> Starting service '$ServiceName'..." -ForegroundColor Cyan
Start-Service -Name $ServiceName

$healthUrl = "$($BindUrl.TrimEnd('/'))/healthz"
$ready = $false
for ($i = 0; $i -lt 20; $i++) {
    try {
        $resp = Invoke-WebRequest -Uri $healthUrl -UseBasicParsing -TimeoutSec 2
        if ($resp.StatusCode -eq 200) {
            $ready = $true
            break
        }
    }
    catch {
        Start-Sleep -Seconds 1
    }
}

if (-not $ready) {
    Write-Warning "Service started, but health check at $healthUrl did not respond within 20s. Check logs in '$DataDir\logs'."
}
else {
    Write-Host "==> NikSms Connector is running and healthy!" -ForegroundColor Green
}

Write-Host "    Management Panel: $BindUrl" -ForegroundColor White
Write-Host "    Data Directory:   $DataDir" -ForegroundColor White

if ($ready -and -not $NoBrowser -and [Environment]::UserInteractive) {
    $panelUrl = $BindUrl -replace '^(https?://)(0\.0\.0\.0|\*|\[::\]|::)(?=[:/]|$)', '${1}127.0.0.1'
    try {
        Start-Process $panelUrl | Out-Null
    }
    catch {
        Write-Warning "Could not open browser automatically. Please open $panelUrl manually."
    }
}
