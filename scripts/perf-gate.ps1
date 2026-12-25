param(
    [string]$Exe = "",
    [string]$Rg = "",
    [string]$Preview = "",
    [string]$Baseline = "",
    [string]$Report = "",
    [string]$Runtime = "win-x64",
    [switch]$Publish,
    [switch]$SkipPublish,
    [switch]$SkipBuild,
    [switch]$SkipExe,
    [switch]$SkipPreview,
    [switch]$UpdateBaseline,
    [switch]$Json
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

if ($Publish -and $SkipPublish) {
    Write-Error "-Publish and -SkipPublish cannot be used together."
    exit 2
}

if ($env:HTTP_PROXY -or $env:HTTPS_PROXY) {
    $env:HTTP_PROXY = $null
    $env:HTTPS_PROXY = $null
    $env:NO_PROXY = "api.nuget.org,*.nuget.org,nuget.org,globalcdn.nuget.org,*.azure.cn"
}

if (-not $SkipBuild) {
    Write-Host "== Build Release =="
    dotnet build Awaf.slnx -c Release --nologo -v q | Out-Host
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

if ($Publish) {
    Write-Host "== Publish AOT (SizeOptimized) =="
    & (Join-Path $PSScriptRoot "publish-aot.ps1") -Runtime $Runtime -SizeOptimized
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    $outDir = Join-Path $root "artifacts\publish-aot"
    $rgDst = Join-Path $outDir "rg.exe"
    if (-not (Test-Path $rgDst)) {
        $rgCandidates = @(
            (Join-Path $root "artifacts\rg.exe"),
            (Join-Path $root "tools\rg.exe")
        )
        $rgSrc = $rgCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
        if ($rgSrc) {
            Copy-Item -Force $rgSrc $rgDst
            Write-Host "Copied rg sidecar: $rgDst"
        } else {
            Write-Warning "rg.exe sidecar not found; content search will fall back to the managed scanner."
        }
    }
}

$previewExe = Join-Path $root "tools\Awaf.Preview\bin\Release\net10.0-windows\Awaf.Preview.exe"
if (-not $SkipPreview -and -not $Preview) {
    if (-not $SkipBuild -or -not (Test-Path $previewExe)) {
        Write-Host "== Build Awaf.Preview =="
        dotnet build (Join-Path $root "tools\Awaf.Preview\Awaf.Preview.csproj") -c Release --nologo -v q | Out-Host
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    }
}

$gateExe = Join-Path $root "tools\Awaf.Gate\bin\Release\net10.0\Awaf.Gate.exe"
if (-not (Test-Path $gateExe)) {
    Write-Host "== Build Awaf.Gate =="
    dotnet build (Join-Path $root "tools\Awaf.Gate\Awaf.Gate.csproj") -c Release --nologo -v q | Out-Host
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

$gateArgs = @()
if ($Exe) { $gateArgs += @("--exe", $Exe) }
if ($Rg) { $gateArgs += @("--rg", $Rg) }
if ($Preview) { $gateArgs += @("--preview", $Preview) }
elseif (-not $SkipPreview -and (Test-Path $previewExe)) { $gateArgs += @("--preview", $previewExe) }
if ($Baseline) { $gateArgs += @("--baseline", $Baseline) }
if ($Report) { $gateArgs += @("--report", $Report) }
if ($SkipExe) { $gateArgs += "--skip-exe" }
if ($SkipPreview) { $gateArgs += "--skip-preview" }
if ($UpdateBaseline) { $gateArgs += "--update-baseline" }
if ($Json) { $gateArgs += "--json" }

& $gateExe @gateArgs
exit $LASTEXITCODE
