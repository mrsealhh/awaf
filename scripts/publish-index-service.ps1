param(
    [string]$Output = "artifacts\publish-service",
    [string]$Runtime = "win-x64"
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
if (Test-Path $Output) { Remove-Item -Recurse -Force $Output }
dotnet publish "src\Awaf.IndexService\Awaf.IndexService.csproj" -c Release -r $Runtime -p:PublishAot=true -o $Output --nologo -v q
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
Write-Host "Index service ready: $(Join-Path $Output 'Awaf.IndexService.exe')"
