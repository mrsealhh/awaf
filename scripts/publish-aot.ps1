param(
    [string]$Runtime = "win-x64",
    [string]$Output = "artifacts\publish-aot",
    [switch]$SizeOptimized
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

if ($env:HTTP_PROXY -or $env:HTTPS_PROXY) {
    $env:HTTP_PROXY = $null
    $env:HTTPS_PROXY = $null
    $env:NO_PROXY = "api.nuget.org,*.nuget.org,nuget.org,globalcdn.nuget.org,*.azure.cn"
}

if (Test-Path $Output) { Remove-Item -Recurse -Force $Output }
$publishArgs = @(
    "publish", "src\Awaf.App\Awaf.App.csproj",
    "-c", "Release", "-r", $Runtime,
    "-p:PublishAot=true",
    "-o", $Output,
    "--nologo", "-v", "q"
)
if ($SizeOptimized) { $publishArgs += "-p:SizeOptimized=true" }

dotnet @publishArgs | Out-Host
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$exe = Join-Path $Output "Awaf.exe"
if (Test-Path $exe) {
    $sizeMb = [Math]::Round((Get-Item $exe).Length / 1MB, 2)
    Write-Host "NativeAOT publish ready: $exe ($sizeMb MB)"
} else {
    Write-Host "Publish finished. Output: $Output"
}
