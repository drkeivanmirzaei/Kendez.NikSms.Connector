#Requires -RunAsAdministrator
[CmdletBinding()]
param(
    [string]$ServiceName = "NikSmsConnector",
    [string]$InstallDir = "C:\Program Files\NikSmsConnector",
    [string]$DataDir = "C:\ProgramData\NikSmsConnector",
    [switch]$PurgeData
)

$ErrorActionPreference = "Stop"

$existing = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
if ($null -ne $existing) {
    if ($existing.Status -ne [System.ServiceProcess.ServiceControllerStatus]::Stopped) {
        Write-Host "==> Stopping service '$ServiceName'..." -ForegroundColor Yellow
        Stop-Service -Name $ServiceName -Force
        $existing.WaitForStatus([System.ServiceProcess.ServiceControllerStatus]::Stopped, [TimeSpan]::FromSeconds(20))
    }

    Write-Host "==> Removing service '$ServiceName'..." -ForegroundColor Cyan
    & sc.exe delete $ServiceName | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "sc.exe delete failed with exit code $LASTEXITCODE" }
}
else {
    Write-Host "==> Service '$ServiceName' is not installed." -ForegroundColor DarkGray
}

if (Test-Path $InstallDir) {
    Write-Host "==> Removing install directory '$InstallDir'..." -ForegroundColor Cyan
    Remove-Item -Recurse -Force $InstallDir
}

if ($PurgeData -and (Test-Path $DataDir)) {
    Write-Host "==> Purging data directory '$DataDir'..." -ForegroundColor Yellow
    Remove-Item -Recurse -Force $DataDir
}
elseif (Test-Path $DataDir) {
    Write-Host "==> Data directory preserved at '$DataDir' (pass -PurgeData to delete)." -ForegroundColor DarkGray
}

Write-Host "==> Uninstall complete." -ForegroundColor Green
