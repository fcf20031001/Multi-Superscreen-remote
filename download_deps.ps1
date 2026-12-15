param(
    [switch]$ApolloOnly,
    [switch]$MoonlightOnly
)

$ErrorActionPreference = "Stop"
$dlDir = Join-Path $PSScriptRoot "downloads"
New-Item -ItemType Directory -Force $dlDir | Out-Null

$apolloUrl = "https://github.com/ClassicOldSong/Apollo/releases/download/v0.4.6/Apollo-0.4.6.exe"
$moonlightUrl = "https://github.com/moonlight-stream/moonlight-qt/releases/download/v6.2.0/MoonlightPortable-x64-6.2.0.zip"

function Download-IfMissing([string]$url, [string]$dest) {
    if (Test-Path $dest) {
        Write-Host "[OK] Already exists: $dest" -ForegroundColor Green
        return
    }
    Write-Host "[DL] Downloading $url -> $dest ..." -ForegroundColor Cyan
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    Invoke-WebRequest -Uri $url -OutFile $dest -UseBasicParsing
    Write-Host "[OK] Downloaded: $dest" -ForegroundColor Green
}

if (-not $MoonlightOnly) {
    Download-IfMissing $apolloUrl (Join-Path $dlDir "Apollo-0.4.6.exe")
}
if (-not $ApolloOnly) {
    Download-IfMissing $moonlightUrl (Join-Path $dlDir "MoonlightPortable-x64-6.2.0.zip")
}
