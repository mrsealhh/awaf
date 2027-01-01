param(
    [string]$Version = "0.21.11",
    [string]$PublishDir = "artifacts\publish-aot",
    [string]$RipgrepExe = "artifacts\rg.exe",
    [switch]$SkipPublish
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

function Find-Iscc {
    $candidates = @(
        "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
        "C:\Program Files\Inno Setup 6\ISCC.exe",
        (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe")
    )
    foreach ($c in $candidates) { if (Test-Path $c) { return $c } }
    $cmd = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    return $null
}

$iscc = Find-Iscc
if (-not $iscc) {
    Write-Error "Inno Setup 6 (ISCC.exe) was not found. Install it or run scripts\publish-aot.ps1 for the portable build only."
    exit 2
}

if (-not $SkipPublish) {
    & (Join-Path $PSScriptRoot "publish-aot.ps1") -SizeOptimized -Output $PublishDir | Out-Host
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    & (Join-Path $PSScriptRoot "publish-index-service.ps1") | Out-Host
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}
$serviceExe = Join-Path $root "artifacts\publish-service\Awaf.IndexService.exe"
$serviceArg = if (Test-Path $serviceExe) { "/DServiceExe=$serviceExe" } else { "/DServiceExe=nonexistent" }

$exe = Join-Path $root (Join-Path $PublishDir "Awaf.exe")
if (-not (Test-Path $exe)) {
    Write-Error "Published executable not found: $exe"
    exit 2
}

$rgArgs = @()
$rgPath = if ([System.IO.Path]::IsPathRooted($RipgrepExe)) { $RipgrepExe } else { Join-Path $root $RipgrepExe }
if (Test-Path $rgPath) {
    $rgArgs = @("/DRgExe=$((Resolve-Path $rgPath).Path)")
    Write-Host "Bundling ripgrep sidecar: $((Resolve-Path $rgPath).Path)"
} else {
    Write-Host "Ripgrep sidecar not provided; installer builds without rg.exe (scan fallback remains)."
}

& $iscc "installer\Awaf.iss" "/DAwafExe=$exe" "/DAwafVersion=$Version" "/DServiceExe=$serviceExe" @rgArgs | Out-Host
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$setup = Join-Path $root "artifacts\Awaf-Setup.exe"
if (-not (Test-Path $setup)) {
    Write-Error "Installer was not produced: $setup"
    exit 2
}
$sizeMb = [Math]::Round((Get-Item $setup).Length / 1MB, 2)
$hash = (Get-FileHash $setup -Algorithm SHA256).Hash
Write-Host "Installer ready: $setup ($sizeMb MB, SHA-256 $hash)"
