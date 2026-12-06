[CmdletBinding()]
param(
    [string[]]$Rids = @("win-x64", "linux-x64", "linux-arm64"),
    [string]$Version = "",
    [switch]$SkipFrontend,
    [switch]$SkipNuGet,
    [switch]$SyncToWebService,
    [string]$WebServiceConnectorDir = ""
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot
$WebDir = Join-Path $RepoRoot "src\NikSms.Connector.Web"
$HostProj = Join-Path $RepoRoot "src\NikSms.Connector.Host\NikSms.Connector.Host.csproj"
$ArtifactsRoot = Join-Path $RepoRoot "artifacts"
$Utf8NoBom = New-Object System.Text.UTF8Encoding($false)

if ([string]::IsNullOrWhiteSpace($Version)) {
    [xml]$projXml = Get-Content -Path $HostProj
    $Version = ([string]$projXml.Project.PropertyGroup.Version | Select-Object -First 1).Trim()
    if ([string]::IsNullOrWhiteSpace($Version)) {
        $Version = "1.0.0"
    }
}
$Version = $Version.TrimStart('v')

$WebReleaseRoot = Join-Path $ArtifactsRoot "web-release"
$ReleaseVersionDir = Join-Path $WebReleaseRoot ("releases\v" + $Version)
$NuGetOutDir = Join-Path $ArtifactsRoot "nuget"

if (-not $SkipFrontend) {
    Write-Host "==> Building embedded React SPA..." -ForegroundColor Cyan
    Push-Location $WebDir
    try {
        if (-not (Test-Path (Join-Path $WebDir "node_modules"))) {
            npm ci
            if ($LASTEXITCODE -ne 0) { throw "npm ci failed with exit code $LASTEXITCODE" }
        }
        npm run build
        if ($LASTEXITCODE -ne 0) { throw "npm run build failed with exit code $LASTEXITCODE" }
    }
    finally {
        Pop-Location
    }
}

New-Item -ItemType Directory -Force -Path $ArtifactsRoot | Out-Null
New-Item -ItemType Directory -Force -Path $ReleaseVersionDir | Out-Null

$checksumLines = New-Object System.Collections.Generic.List[string]
$archiveChecksumLines = New-Object System.Collections.Generic.List[string]

foreach ($rid in $Rids) {
    $outDir = Join-Path $ArtifactsRoot $rid
    if (Test-Path $outDir) {
        Remove-Item -Recurse -Force $outDir
    }
    New-Item -ItemType Directory -Force -Path $outDir | Out-Null

    Write-Host "==> Publishing single-file self-contained binary for $rid (v$Version)..." -ForegroundColor Cyan
    dotnet publish $HostProj `
        -c Release `
        -r $rid `
        --self-contained true `
        -p:PublishSingleFile=true `
        -p:DebugType=none `
        -p:Version=$Version `
        -o $outDir

    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed for $rid with exit code $LASTEXITCODE"
    }

    if ($rid -like "win-*") {
        $deploySrc = Join-Path $RepoRoot "deploy\windows\*"
        Copy-Item -Path $deploySrc -Destination $outDir -Recurse -Force
        $binaryPath = Join-Path $outDir "niksms-connector.exe"

        $archiveName = "niksms-connector-$rid.zip"
        $archivePath = Join-Path $ReleaseVersionDir $archiveName
        if (Test-Path $archivePath) { Remove-Item -Force $archivePath }
        Compress-Archive -Path (Join-Path $outDir "*") -DestinationPath $archivePath -Force
    }
    else {
        $deploySrc = Join-Path $RepoRoot "deploy\linux\*"
        Copy-Item -Path $deploySrc -Destination $outDir -Recurse -Force
        $binaryPath = Join-Path $outDir "niksms-connector"

        $archiveName = "niksms-connector-$rid.tar.gz"
        $archivePath = Join-Path $ReleaseVersionDir $archiveName
        if (Test-Path $archivePath) { Remove-Item -Force $archivePath }
        & tar -czf $archivePath -C $outDir .
        if ($LASTEXITCODE -ne 0) {
            throw "tar failed for $rid with exit code $LASTEXITCODE"
        }
    }

    if (Test-Path $binaryPath) {
        $hash = (Get-FileHash -Path $binaryPath -Algorithm SHA256).Hash.ToLowerInvariant()
        $relPath = "$rid/$(Split-Path -Leaf $binaryPath)"
        $checksumLines.Add("$hash  $relPath")
    }

    if (Test-Path $archivePath) {
        $archiveHash = (Get-FileHash -Path $archivePath -Algorithm SHA256).Hash.ToLowerInvariant()
        $archiveChecksumLines.Add("$archiveHash  $archiveName")
    }
}

$sumsPath = Join-Path $ArtifactsRoot "SHA256SUMS.txt"
[System.IO.File]::WriteAllText($sumsPath, (($checksumLines -join "`n") + "`n"), $Utf8NoBom)

$archiveSumsPath = Join-Path $ReleaseVersionDir "SHA256SUMS.txt"
[System.IO.File]::WriteAllText($archiveSumsPath, (($archiveChecksumLines -join "`n") + "`n"), $Utf8NoBom)

Copy-Item -Path (Join-Path $RepoRoot "deploy\web\install.sh") -Destination (Join-Path $WebReleaseRoot "install.sh") -Force
Copy-Item -Path (Join-Path $RepoRoot "deploy\web\install.ps1") -Destination (Join-Path $WebReleaseRoot "install.ps1") -Force

$latestObj = [ordered]@{
    version       = $Version
    releasedAtUtc = (Get-Date).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ")
    basePath      = "releases/v$Version"
}
$latestJson = ($latestObj | ConvertTo-Json -Depth 3) + "`n"
[System.IO.File]::WriteAllText((Join-Path $WebReleaseRoot "latest.json"), $latestJson, $Utf8NoBom)

if (-not $SkipNuGet) {
    Write-Host "==> Packing NuGet Global Tool (Kendez.NikSms.Connector v$Version)..." -ForegroundColor Cyan
    New-Item -ItemType Directory -Force -Path $NuGetOutDir | Out-Null
    dotnet pack $HostProj -c Release -p:Version=$Version -o $NuGetOutDir
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet pack failed with exit code $LASTEXITCODE"
    }
}

if ($SyncToWebService) {
    if ([string]::IsNullOrWhiteSpace($WebServiceConnectorDir)) {
        $WebServiceConnectorDir = Join-Path (Split-Path -Parent $RepoRoot) "Kendez.NikSms.WebService\Kendez.NikSms.WebService.Endpoint\wwwroot\connector"
    }
    $targetReleasesDir = Join-Path $WebServiceConnectorDir ("releases\v" + $Version)
    New-Item -ItemType Directory -Force -Path $WebServiceConnectorDir | Out-Null
    New-Item -ItemType Directory -Force -Path $targetReleasesDir | Out-Null

    Copy-Item -Path (Join-Path $WebReleaseRoot "install.sh") -Destination (Join-Path $WebServiceConnectorDir "install.sh") -Force
    Copy-Item -Path (Join-Path $WebReleaseRoot "install.ps1") -Destination (Join-Path $WebServiceConnectorDir "install.ps1") -Force
    Copy-Item -Path (Join-Path $WebReleaseRoot "latest.json") -Destination (Join-Path $WebServiceConnectorDir "latest.json") -Force
    Copy-Item -Path (Join-Path $ReleaseVersionDir "*") -Destination $targetReleasesDir -Recurse -Force
    Write-Host "==> Synced web-release to $WebServiceConnectorDir" -ForegroundColor Green
}

Write-Host "==> Publish complete!" -ForegroundColor Green
Write-Host "    Checksums:   $sumsPath"
Write-Host "    Web Release: $WebReleaseRoot"
if (-not $SkipNuGet) {
    Write-Host "    NuGet Pack:  $NuGetOutDir"
}
if ($SyncToWebService) {
    Write-Host "    WebService:  $WebServiceConnectorDir"
}
