[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$Version,
    [string]$Message = "",
    [switch]$SkipFrontend,
    [switch]$SkipNuGet,
    [switch]$NoPush,
    [string]$WebServiceConnectorDir = ""
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot
$HostProj = Join-Path $RepoRoot "src\NikSms.Connector.Host\NikSms.Connector.Host.csproj"
$PublishScript = Join-Path $PSScriptRoot "publish.ps1"

$cleanVersion = $Version.Trim().TrimStart('v')
if ($cleanVersion -notmatch '^\d+\.\d+\.\d+$') {
    throw "Version must be semantic (e.g. 1.3.2), got '$Version'."
}

Write-Host "==> Updating <Version> in NikSms.Connector.Host.csproj to $cleanVersion..." -ForegroundColor Cyan
$csprojText = Get-Content -Path $HostProj -Raw
if ($csprojText -notmatch '<Version>[^<]+</Version>') {
    throw "<Version> tag not found in $HostProj."
}
$csprojText = $csprojText -replace '<Version>[^<]+</Version>', "<Version>$cleanVersion</Version>"
$csprojText = $csprojText -replace '\r?\n\s*<InformationalVersion>[^<]+</InformationalVersion>', ''
Set-Content -Path $HostProj -Value $csprojText -NoNewline

Write-Host "==> Running publish.ps1 with -SyncToWebService..." -ForegroundColor Cyan
$publishArgs = @{
    Version          = $cleanVersion
    SyncToWebService = $true
}
if ($SkipFrontend) { $publishArgs['SkipFrontend'] = $true }
if ($SkipNuGet) { $publishArgs['SkipNuGet'] = $true }
if (-not [string]::IsNullOrWhiteSpace($WebServiceConnectorDir)) {
    $publishArgs['WebServiceConnectorDir'] = $WebServiceConnectorDir
}
& $PublishScript @publishArgs

if (-not $NoPush) {
    $commitMsg = if ([string]::IsNullOrWhiteSpace($Message)) {
        "Release v$cleanVersion"
    } else {
        "Release v${cleanVersion}: $Message"
    }

    Write-Host "==> Committing, tagging v$cleanVersion, and pushing..." -ForegroundColor Cyan
    Push-Location $RepoRoot
    try {
        git add -A
        if ($LASTEXITCODE -ne 0) { throw "git add failed" }
        git commit -m $commitMsg
        if ($LASTEXITCODE -ne 0) { throw "git commit failed" }
        git tag "v$cleanVersion"
        if ($LASTEXITCODE -ne 0) { throw "git tag failed" }
        git push
        if ($LASTEXITCODE -ne 0) { throw "git push failed" }
        git push origin "v$cleanVersion"
        if ($LASTEXITCODE -ne 0) { throw "git push tag failed" }
    }
    finally {
        Pop-Location
    }
}

Write-Host "==> Release v$cleanVersion complete and synced to WebService!" -ForegroundColor Green
Write-Host "    Remember to commit & deploy Kendez.NikSms.WebService wwwroot/connector/." -ForegroundColor Yellow
