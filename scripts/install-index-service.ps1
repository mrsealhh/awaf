param(
    [string]$ServiceExe = ""
)
$ErrorActionPreference = "Stop"
if (-not $ServiceExe) {
    $candidates = @(
        (Join-Path $env:ProgramFiles "Awaf\Awaf.IndexService.exe"),
        (Join-Path $env:LOCALAPPDATA "Programs\Awaf\Awaf.IndexService.exe"),
        (Join-Path $PSScriptRoot "..\artifacts\publish-service\Awaf.IndexService.exe")
    )
    $ServiceExe = $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1
}
if (-not $ServiceExe -or -not (Test-Path $ServiceExe)) { throw "Service executable not found. Pass -ServiceExe <path>." }
$exe = (Resolve-Path $ServiceExe).Path
Write-Host "Installing AwafIndexService (requires Administrator): $exe"
sc.exe create AwafIndexService binPath= "`"$exe`"" start= auto DisplayName= "Awaf Index Service" | Out-Host
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
sc.exe description AwafIndexService "Awaf high-privilege NTFS MFT/USN filename index service" | Out-Null
sc.exe start AwafIndexService | Out-Host
Write-Host "AwafIndexService installed. Pipe: \\.\pipe\awaf-index-v1"
