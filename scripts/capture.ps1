param(
    [string]$OutDir = "docs\assets"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

# NuGet restore should go direct when a local HTTP proxy is configured for other tools.
if ($env:HTTP_PROXY -or $env:HTTPS_PROXY) {
    $env:HTTP_PROXY = $null
    $env:HTTPS_PROXY = $null
    $env:NO_PROXY = "api.nuget.org,*.nuget.org,nuget.org,globalcdn.nuget.org,*.azure.cn"
}

if (-not (Test-Path (Join-Path $root "demo\Studio"))) {
    python tools\make_demo.py
}

dotnet build tools\Awaf.Preview\Awaf.Preview.csproj -c Release --nologo -v q | Out-Host
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

$shots = @(
    @{ Name = "screenshot-home-dark.png";      Scene = "home";      Theme = "dark";  Accent = "aurora" },
    @{ Name = "screenshot-files-dark.png";     Scene = "files";     Theme = "dark";  Accent = "aurora" },
    @{ Name = "screenshot-files-light.png";    Scene = "files";     Theme = "light"; Accent = "aurora" },
    @{ Name = "screenshot-icons-dark.png";     Scene = "icons";     Theme = "dark";  Accent = "aurora" },
    @{ Name = "screenshot-list-dark.png";      Scene = "list";      Theme = "dark";  Accent = "aurora" },
    @{ Name = "screenshot-photos-dark.png";    Scene = "photos";    Theme = "dark";  Accent = "aurora" },
    @{ Name = "screenshot-columns-dark.png";   Scene = "columns";   Theme = "dark";  Accent = "aurora" },
    @{ Name = "screenshot-quicklook-dark.png"; Scene = "quicklook"; Theme = "dark";  Accent = "aurora" },
    @{ Name = "screenshot-command-dark.png";   Scene = "command";   Theme = "dark";  Accent = "aurora" },
    @{ Name = "screenshot-context-dark.png";   Scene = "context";   Theme = "dark";  Accent = "aurora" },
    @{ Name = "screenshot-settings-dark.png";  Scene = "settings";  Theme = "dark";  Accent = "aurora" },
    @{ Name = "screenshot-settings-agent-dark.png"; Scene = "settings-agent"; Theme = "dark"; Accent = "aurora" },
    @{ Name = "screenshot-agent-activity-dark.png"; Scene = "agent-activity"; Theme = "dark"; Accent = "aurora" },
    @{ Name = "screenshot-theme-dark.png";     Scene = "theme";     Theme = "dark";  Accent = "aurora" },
    @{ Name = "screenshot-history-dark.png";   Scene = "history";   Theme = "dark";  Accent = "aurora" },
    @{ Name = "screenshot-minimal-dark.png";   Scene = "minimal";   Theme = "dark";  Accent = "aurora" },
    @{ Name = "screenshot-quicksearch-dark.png"; Scene = "quicksearch"; Theme = "dark"; Accent = "aurora" },
    @{ Name = "screenshot-library-dark.png";   Scene = "library";   Theme = "dark";  Accent = "aurora" },
    @{ Name = "screenshot-content-dark.png";   Scene = "content";   Theme = "dark";  Accent = "aurora" },
    @{ Name = "screenshot-archivebrowse-dark.png"; Scene = "archivebrowse"; Theme = "dark"; Accent = "aurora" },
    @{ Name = "screenshot-backdrop-dark.png";  Scene = "backdrop";  Theme = "dark";  Accent = "aurora" },
    @{ Name = "screenshot-properties-dark.png";Scene = "properties";Theme = "dark";  Accent = "aurora" },
    @{ Name = "screenshot-batch-dark.png";     Scene = "batch";     Theme = "dark";  Accent = "aurora" },
    @{ Name = "screenshot-archive-dark.png";   Scene = "archive";   Theme = "dark";  Accent = "aurora" },
    @{ Name = "screenshot-markdown-dark.png";  Scene = "markdown";  Theme = "dark";  Accent = "aurora" },
    @{ Name = "screenshot-code-dark.png";      Scene = "code";      Theme = "dark";  Accent = "aurora" },
    @{ Name = "screenshot-media-dark.png";     Scene = "media";     Theme = "dark";  Accent = "aurora" },
    @{ Name = "screenshot-tabs-dark.png";      Scene = "tabs";      Theme = "dark";  Accent = "aurora" },
    @{ Name = "screenshot-update-dark.png";    Scene = "update";    Theme = "dark";  Accent = "aurora" },
    @{ Name = "screenshot-about-dark.png";     Scene = "about";     Theme = "dark";  Accent = "aurora" }
)

foreach ($shot in $shots) {
    $out = Join-Path $OutDir $shot.Name
    dotnet run --project tools\Awaf.Preview\Awaf.Preview.csproj -c Release --no-build -- --scene $shot.Scene --theme $shot.Theme --accent $shot.Accent --out $out | Out-Host
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}
Write-Host "Captured $($shots.Count) screenshots into $OutDir."
