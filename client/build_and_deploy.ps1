param(
    [string]$Target = "",
    [string]$RemoteBase = "D:\ApolloDual",
    [switch]$BuildOnly,
    [switch]$PackageLocal
)
$ErrorActionPreference = "Stop"
$clientDir = $PSScriptRoot
$root = Split-Path $clientDir -Parent
$dist = Join-Path $root "dist_client"
New-Item -ItemType Directory -Force $dist | Out-Null

$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /optimize /platform:x64 /target:winexe `
    /r:System.Windows.Forms.dll `
    /r:System.Drawing.dll `
    /r:System.Web.Extensions.dll `
    /out:"$dist\ApolloDualLauncher.exe" `
    "$clientDir\Launcher.cs"

if ($LASTEXITCODE -ne 0) { throw "csc compile failed" }
Write-Host "Compiled ApolloDualLauncher.exe -> $dist\ApolloDualLauncher.exe" -ForegroundColor Green

$moonZip = Join-Path $root "downloads\MoonlightPortable-x64-6.2.0.zip"
if ($PackageLocal) {
    if (-not (Test-Path $moonZip)) {
        $dlScript = Join-Path $root "download_deps.ps1"
        if (Test-Path $dlScript) { & $dlScript -MoonlightOnly }
    }
    $pkgDir = Join-Path $dist "ApolloDual_Client"
    New-Item -ItemType Directory -Force $pkgDir | Out-Null
    Copy-Item "$dist\ApolloDualLauncher.exe" (Join-Path $pkgDir "ApolloDualLauncher.exe") -Force
    $m1 = Join-Path $pkgDir "Moonlight_Screen1"
    $m2 = Join-Path $pkgDir "Moonlight_Screen2"
    if (Test-Path $moonZip) {
        if (-not (Test-Path (Join-Path $m1 "Moonlight.exe"))) { Expand-Archive $moonZip -DestinationPath $m1 -Force }
        if (-not (Test-Path (Join-Path $m2 "Moonlight.exe"))) { Expand-Archive $moonZip -DestinationPath $m2 -Force }
    }
    Write-Host "Packaged portable client -> $pkgDir" -ForegroundColor Green
}

if ($BuildOnly -or [string]::IsNullOrWhiteSpace($Target)) {
    Write-Host "Done. Pass -Target `"user@host_ip`" -RemoteBase `"D:\ApolloDual`" to deploy via SSH/SCP, or -PackageLocal to build a portable folder." -ForegroundColor Cyan
    exit 0
}

$remoteBaseSlash = $RemoteBase.Replace('\', '/')
$prepCmd = @"
`$base = '$RemoteBase'
New-Item -ItemType Directory -Force `$base | Out-Null
Stop-Process -Name ApolloDualLauncher,Moonlight -Force -ErrorAction SilentlyContinue
`$m1 = Join-Path `$base 'Moonlight_Screen1\Moonlight.exe'
`$m2 = Join-Path `$base 'Moonlight_Screen2\Moonlight.exe'
Write-Output ((Test-Path `$m1) -and (Test-Path `$m2))
"@
$prepB64 = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($prepCmd))
$hasMoon = ssh -o BatchMode=yes -o ConnectTimeout=25 $Target "powershell -NoProfile -EncodedCommand $prepB64" 2>&1
if ($LASTEXITCODE -ne 0) { throw "SSH prep failed: $hasMoon" }

if ("$hasMoon" -match "True") {
    scp -o BatchMode=yes -o ConnectTimeout=30 "$dist\ApolloDualLauncher.exe" "${Target}:${remoteBaseSlash}/" 2>&1
    if ($LASTEXITCODE -ne 0) { throw "SCP failed" }
} else {
    if (-not (Test-Path $moonZip)) {
        $dlScript = Join-Path $root "download_deps.ps1"
        if (Test-Path $dlScript) { & $dlScript -MoonlightOnly }
    }
    scp -o BatchMode=yes -o ConnectTimeout=30 "$dist\ApolloDualLauncher.exe" $moonZip "${Target}:${remoteBaseSlash}/" 2>&1
    if ($LASTEXITCODE -ne 0) { throw "SCP failed" }
}

$remoteScript = @"
`$base = '$RemoteBase'
New-Item -ItemType Directory -Force `$base | Out-Null
Stop-Process -Name ApolloDualLauncher,Moonlight -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 300

`$m1 = Join-Path `$base 'Moonlight_Screen1'
`$m2 = Join-Path `$base 'Moonlight_Screen2'
`$zipPath = Join-Path `$base 'MoonlightPortable-x64-6.2.0.zip'
if ((-not (Test-Path (Join-Path `$m1 'Moonlight.exe'))) -and (Test-Path `$zipPath)) {
    Expand-Archive `$zipPath -DestinationPath `$m1 -Force
}
if ((-not (Test-Path (Join-Path `$m2 'Moonlight.exe'))) -and (Test-Path `$zipPath)) {
    Expand-Archive `$zipPath -DestinationPath `$m2 -Force
}
Remove-Item `$zipPath -Force -ErrorAction SilentlyContinue

`$desktop = [Environment]::GetFolderPath('Desktop')
if (-not (Test-Path `$desktop)) { `$desktop = Join-Path `$env:USERPROFILE 'Desktop' }
`$wsh = New-Object -ComObject WScript.Shell
`$lnk = `$wsh.CreateShortcut((Join-Path `$desktop 'Apollo双超级屏远控.lnk'))
`$lnk.TargetPath = Join-Path `$base 'ApolloDualLauncher.exe'
`$lnk.WorkingDirectory = `$base
`$lnk.Description = 'Apollo Dual Super Screen Remote Launcher'
`$lnk.Save()
Write-Host "Deployed ApolloDual to `$base and created shortcut on `$desktop"
Get-ChildItem `$base | Select-Object Name
"@
$b64 = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($remoteScript))
ssh -o BatchMode=yes -o ConnectTimeout=30 $Target "powershell -NoProfile -EncodedCommand $b64" 2>&1
