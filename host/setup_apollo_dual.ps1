# Admin UAC script: installs Apollo + SudoVDA, configures Dual Instances (47989 & 48989), firewall, privacy daemon, and starts both
param(
    [string]$Username = "admin",
    [string]$Password = ""
)
$ErrorActionPreference = "Continue"
$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) {
    $argList = "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`" -Username `"$Username`""
    if (-not [string]::IsNullOrEmpty($Password)) { $argList += " -Password `"$Password`"" }
    Start-Process powershell -Verb RunAs -ArgumentList $argList
    exit 0
}

$hostDir = $PSScriptRoot
$rootDir = Split-Path $hostDir -Parent
$logFile = Join-Path $rootDir "install.log"
try { Start-Transcript -Path $logFile -Force | Out-Null } catch {}

try {
    $installer = Join-Path $rootDir "downloads\Apollo-0.4.6.exe"
    if (-not (Test-Path $installer)) {
        $dlScript = Join-Path $rootDir "download_deps.ps1"
        if (Test-Path $dlScript) {
            Write-Host "Downloading Apollo & Moonlight dependencies..." -ForegroundColor Cyan
            & $dlScript -ApolloOnly
        }
    }
    if (-not (Test-Path $installer)) {
        throw "Missing Apollo installer: $installer"
    }

    Write-Host "[1/6] Cleaning up old SuperDesk / Parsec VDD / existing Apollo..." -ForegroundColor Cyan
    Get-CimInstance Win32_Process -Filter "Name='python.exe'" -ErrorAction SilentlyContinue | Where-Object { $_.CommandLine -match "superdesk" } | ForEach-Object {
        Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue
    }
    Get-PnpDevice -Class Display -ErrorAction SilentlyContinue | Where-Object { $_.FriendlyName -match "Parsec" } | ForEach-Object {
        Disable-PnpDevice -InstanceId $_.InstanceId -Confirm:$false -ErrorAction SilentlyContinue
        cmd.exe /c "pnputil /remove-device `"$($_.InstanceId)`" >nul 2>&1"
    }
    cmd.exe /c 'schtasks /End /TN "ApolloInstance2" >nul 2>&1'
    Get-Process Apollo2Host,sunshine -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    cmd.exe /c 'net stop ApolloService >nul 2>&1'

    $apolloDir = @("C:\Program Files\Apollo", "C:\Program Files\Sunshine") | Where-Object { Test-Path (Join-Path $_ "sunshine.exe") } | Select-Object -First 1
    if (-not $apolloDir) {
        if (-not (Test-Path $installer)) {
            throw "Missing Apollo installer: $installer (run download_deps.ps1 first)"
        }
        Write-Host "[2/6] Installing Apollo v0.4.6 silently..." -ForegroundColor Cyan
        $p = Start-Process -FilePath $installer -ArgumentList "/S" -Wait -PassThru
        Write-Host "Apollo installer exit code: $($p.ExitCode)"
        $apolloDir = @("C:\Program Files\Apollo", "C:\Program Files\Sunshine") | Where-Object { Test-Path (Join-Path $_ "sunshine.exe") } | Select-Object -First 1
        if (-not $apolloDir) {
            $reg = Get-ItemProperty "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*" -ErrorAction SilentlyContinue | Where-Object { $_.DisplayName -match "Apollo" } | Select-Object -First 1
            if ($reg -and $reg.InstallLocation -and (Test-Path (Join-Path $reg.InstallLocation "sunshine.exe"))) {
                $apolloDir = $reg.InstallLocation.TrimEnd('\')
            }
        }
    } else {
        Write-Host "[2/6] Apollo already installed at $apolloDir, updating configs..." -ForegroundColor Green
    }
    if (-not $apolloDir) {
        throw "Apollo sunshine.exe not found after installation"
    }
    $sunshineExe = Join-Path $apolloDir "sunshine.exe"

    # Ensure SudoVDA driver and ApolloService are installed
    $hasSudo = Get-CimInstance Win32_PnPSignedDriver -ErrorAction SilentlyContinue | Where-Object { $_.DeviceClass -eq 'DISPLAY' -and $_.DeviceName -match 'SudoMaker' }
    $sudoBat = Join-Path $apolloDir "drivers\sudovda\install.bat"
    if (-not $hasSudo -and (Test-Path $sudoBat)) {
        Write-Host "[3/6] Installing SudoVDA virtual display driver..." -ForegroundColor Cyan
        cmd.exe /c "`"$sudoBat`""
    } else {
        Write-Host "[3/6] SudoVDA driver already installed." -ForegroundColor Green
    }
    if (-not (Get-Service ApolloService -ErrorAction SilentlyContinue)) {
        $svcBat = Join-Path $apolloDir "scripts\install-service.bat"
        if (Test-Path $svcBat) {
            cmd.exe /c "`"$svcBat`""
        }
    }

    # Stop running service/process before writing configs
    Get-Process sunshine -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    cmd.exe /c 'net stop ApolloService >nul 2>&1'
    Start-Sleep -Milliseconds 600

    Write-Host "[4/6] Writing dual-instance configs (47989 & 48989)..." -ForegroundColor Cyan
    $stateDir = "C:\ProgramData\ApolloDual"
    $tokenPath = Join-Path $stateDir "control_token.txt"
    New-Item -ItemType Directory -Force $stateDir | Out-Null
    if ([string]::IsNullOrWhiteSpace($Password)) {
        if (Test-Path $tokenPath) {
            $Password = (Get-Content $tokenPath -Raw -Encoding UTF8).Trim()
        }
        if ([string]::IsNullOrWhiteSpace($Password)) {
            $entered = Read-Host "Set Apollo Web UI & privacy control password (press Enter for default: apollo1234)"
            $Password = if ([string]::IsNullOrWhiteSpace($entered)) { "apollo1234" } else { $entered.Trim() }
        }
    }
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText($tokenPath, $Password, $utf8NoBom)

    $cfgDir = Join-Path $apolloDir "config"
    New-Item -ItemType Directory -Force $cfgDir | Out-Null

    $gpu = Get-CimInstance Win32_VideoController -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -match 'NVIDIA|AMD|Radeon|Intel.*Arc' -and $_.Name -notmatch 'Virtual|SudoMaker|GameViewer' } |
        Select-Object -First 1
    $gpuLine = if ($gpu -and $gpu.Name) { "adapter_name = $($gpu.Name)" } else { "" }

    $c1 = (Get-Content (Join-Path $hostDir "apollo1.conf") -Raw).Replace("C:\Program Files\Apollo\config", $cfgDir)
    if ($gpuLine) { $c1 = $c1.Replace("# adapter_name = (auto-detected during setup or left empty for Apollo auto-select)", $gpuLine) }
    [System.IO.File]::WriteAllText((Join-Path $cfgDir "sunshine.conf"), $c1, $utf8NoBom)
    $a1 = (Get-Content (Join-Path $hostDir "apps1.json") -Raw -Encoding UTF8).Replace("__APOLLO_TOKEN__", $Password)
    [System.IO.File]::WriteAllText((Join-Path $cfgDir "apps.json"), $a1, $utf8NoBom)

    $c2 = (Get-Content (Join-Path $hostDir "apollo2.conf") -Raw).Replace("C:\Program Files\Apollo\config", $cfgDir)
    if ($gpuLine) { $c2 = $c2.Replace("# adapter_name = (auto-detected during setup or left empty for Apollo auto-select)", $gpuLine) }
    [System.IO.File]::WriteAllText((Join-Path $cfgDir "apollo2.conf"), $c2, $utf8NoBom)
    Copy-Item (Join-Path $hostDir "apps2.json") (Join-Path $cfgDir "apps2.json") -Force
    Copy-Item (Join-Path $hostDir "privacy_toggle.py") (Join-Path $apolloDir "privacy_toggle.py") -Force
    Copy-Item (Join-Path $hostDir "display_manager.py") (Join-Path $apolloDir "display_manager.py") -Force

    # Repair any stringified bool/int fields in state JSON (bug in sunshine --creds v0.4.6)
    function Repair-ApolloStateJson([string]$statePath) {
        if (-not (Test-Path $statePath)) { return }
        try {
            $obj = (Get-Content $statePath -Raw -Encoding UTF8) | ConvertFrom-Json
            if ($obj.root -and $obj.root.named_devices) {
                foreach ($dev in @($obj.root.named_devices)) {
                    foreach ($bk in @("allow_client_commands", "always_use_virtual_display", "enable_legacy_ordering")) {
                        $prop = $dev.PSObject.Properties[$bk]
                        if ($prop -and ($prop.Value -is [string])) {
                            $dev.$bk = ($prop.Value.ToLower() -eq "true")
                        }
                    }
                    $permProp = $dev.PSObject.Properties["perm"]
                    if ($permProp -and ($permProp.Value -is [string])) {
                        [int64]$n = 0
                        if ([int64]::TryParse($permProp.Value, [ref]$n)) { $dev.perm = $n }
                    }
                }
            }
            $enc = New-Object System.Text.UTF8Encoding($false)
            [System.IO.File]::WriteAllText($statePath, ($obj | ConvertTo-Json -Depth 10), $enc)
        } catch {}
    }

    function Ensure-ApolloCreds([string]$confPath, [string]$statePath) {
        $hasUser = (Test-Path $statePath) -and ((Get-Content $statePath -Raw -Encoding UTF8) -match '"username"\s*:')
        if (-not $hasUser) {
            Start-Process -FilePath $sunshineExe -ArgumentList @("`"$confPath`"", "--creds", $Username, $Password) -WorkingDirectory $apolloDir -Wait -NoNewWindow
        }
        Repair-ApolloStateJson $statePath
    }

    Ensure-ApolloCreds (Join-Path $cfgDir "sunshine.conf") (Join-Path $cfgDir "sunshine_state.json")
    Ensure-ApolloCreds (Join-Path $cfgDir "apollo2.conf") (Join-Path $cfgDir "apollo2_state.json")

    Write-Host "[5/6] Configuring Windows Firewall rules..." -ForegroundColor Cyan
    Remove-NetFirewallRule -DisplayName "Apollo Dual TCP" -ErrorAction SilentlyContinue
    Remove-NetFirewallRule -DisplayName "Apollo Dual UDP" -ErrorAction SilentlyContinue
    New-NetFirewallRule -DisplayName "Apollo Dual TCP" -Direction Inbound -Protocol TCP -LocalPort 47984-48010,48984-49010 -Profile Any -Action Allow | Out-Null
    New-NetFirewallRule -DisplayName "Apollo Dual UDP" -Direction Inbound -Protocol UDP -LocalPort 47984-48010,48984-49010 -Profile Any -Action Allow | Out-Null
    cmd.exe /c 'netsh http delete urlacl url=http://+:48995/ >nul 2>&1'
    cmd.exe /c 'netsh http add urlacl url=http://+:48995/ user=Everyone >nul 2>&1'

    Write-Host "[6/6] Starting ApolloService (47989) and ApolloInstance2 (48989, Interactive Session)..." -ForegroundColor Cyan
    cmd.exe /c 'sc.exe config ApolloService start= auto >nul 2>&1'
    $svc = Get-Service ApolloService -ErrorAction SilentlyContinue
    if ($svc -and $svc.Status -ne "Running") {
        Start-Service ApolloService
    }

    # Compile and deploy silent GUI wrapper for Instance 2 in Interactive Session (GPU + SudoVDA + 48995 privacy HTTP server)
    $hostSrc = Join-Path $hostDir "Apollo2Host.exe"
    $hostDst = Join-Path $apolloDir "Apollo2Host.exe"
    $csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
    $csSrc = Join-Path $hostDir "Apollo2Host.cs"
    if ((Test-Path $csc) -and (Test-Path $csSrc)) {
        & $csc /nologo /optimize /platform:x64 /target:winexe /out:"$hostDst" "$csSrc"
        if ($LASTEXITCODE -ne 0) { throw "Failed to compile Apollo2Host.cs" }
    } elseif (Test-Path $hostSrc) {
        Copy-Item $hostSrc $hostDst -Force
    } else {
        throw "Neither csc.exe nor prebuilt Apollo2Host.exe available"
    }

    $userId = "$env:USERDOMAIN\$env:USERNAME"
    $action = New-ScheduledTaskAction -Execute $hostDst -WorkingDirectory $apolloDir
    $principal = New-ScheduledTaskPrincipal -UserId $userId -LogonType Interactive -RunLevel Highest
    $trigger = New-ScheduledTaskTrigger -AtLogOn -User $userId
    $settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew
    Register-ScheduledTask -TaskName "ApolloInstance2" -Action $action -Principal $principal -Trigger $trigger -Settings $settings -Force | Out-Null
    Start-ScheduledTask -TaskName "ApolloInstance2"

    for ($w = 0; $w -lt 12; $w++) {
        Start-Sleep -Seconds 1
        $up = @(Get-NetTCPConnection -State Listen -ErrorAction SilentlyContinue | Where-Object { $_.LocalPort -in 47989,47990,48989,48990 } | Select-Object -ExpandProperty LocalPort -Unique)
        if ($up.Count -ge 4) { break }
    }
    Write-Host "`n--- Listening Ports ---" -ForegroundColor Yellow
    Get-NetTCPConnection -State Listen -ErrorAction SilentlyContinue | Where-Object { $_.LocalPort -in 47989,47990,48989,48990 } | Select-Object LocalAddress,LocalPort,OwningProcess | Sort-Object LocalPort | Format-Table -AutoSize
    Write-Host "--- Display Drivers ---" -ForegroundColor Yellow
    Get-CimInstance Win32_PnPSignedDriver | Where-Object { $_.DeviceClass -eq 'DISPLAY' } | Select-Object DeviceName,DriverProviderName | Format-Table -AutoSize
    Write-Host "Apollo Dual Instances READY! (User: $Username)" -ForegroundColor Green
}
catch {
    Write-Host "`n[ERROR] $($_.Exception.Message)" -ForegroundColor Red
    Write-Host $_.ScriptStackTrace -ForegroundColor DarkRed
}
finally {
    try { Stop-Transcript | Out-Null } catch {}
    Write-Host "`nLog saved to: $logFile" -ForegroundColor Gray
    Read-Host "Press Enter to close"
}
