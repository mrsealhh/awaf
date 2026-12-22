param(
    [switch]$SkipScreenshots
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

if ($env:HTTP_PROXY -or $env:HTTPS_PROXY) {
    $env:HTTP_PROXY = $null
    $env:HTTPS_PROXY = $null
    $env:NO_PROXY = "api.nuget.org,*.nuget.org,nuget.org,globalcdn.nuget.org,*.azure.cn"
}

Write-Host "== Build =="
dotnet build Awaf.slnx -c Release --nologo -v q | Out-Host
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "== Tests =="
dotnet test tests\Awaf.Tests\Awaf.Tests.csproj -c Release --no-build --nologo -v q | Out-Host
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

if (-not $SkipScreenshots) {
    Write-Host "== Headless visual checks =="
    $preview = "tools\Awaf.Preview\bin\Release\net10.0-windows\Awaf.Preview.exe"
    $scenes = @("home", "files", "icons", "list", "photos", "columns", "search", "quicklook", "settings", "minimal", "quicksearch", "library", "content", "archivebrowse", "backdrop", "theme", "history", "command", "context", "properties", "batch", "archive", "markdown", "code", "media", "tabs", "update", "about", "prompt", "shortcuts")
    New-Item -ItemType Directory -Force -Path artifacts\preview | Out-Null
    foreach ($scene in $scenes) {
        & $preview --scene $scene --out "artifacts\preview\$scene-dark.png" | Out-Host
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    }
    foreach ($scene in @("home", "files", "icons", "settings")) {
        & $preview --scene $scene --theme light --out "artifacts\preview\$scene-light.png" | Out-Host
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    }
}

Write-Host "Awaf verification passed."
