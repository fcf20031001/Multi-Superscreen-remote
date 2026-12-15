# Admin UAC script: completely uninstall ToDesk & Sunlogin (Oray/AweSun), remove kernel/display drivers, services, registry keys, and ~750MB leftover files
$ErrorActionPreference = "Continue"
$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) {
    Start-Process powershell -Verb RunAs -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`""
    exit 0
}

$hostDir = $PSScriptRoot
$rootDir = Split-Path $hostDir -Parent
$logFile = Join-Path $rootDir "uninstall_remote.log"
try { Start-Transcript -Path $logFile -Force | Out-Null } catch {}

try {
    $sunCn = ([char]0x5411 + [char]0x65E5 + [char]0x8475) # 向日葵

    Write-Host "[1/6] Stopping ToDesk & Sunlogin/Oray processes and services..." -ForegroundColor Cyan
    Get-Process -ErrorAction SilentlyContinue | Where-Object {
        $_.ProcessName -match 'ToDesk|Sunlogin|AweSun|Oray'
    } | Stop-Process -Force -ErrorAction SilentlyContinue

    foreach ($svc in @("ToDesk_Service", "SunloginService", "AweSunService")) {
        cmd.exe /c "net stop $svc >nul 2>&1"
        cmd.exe /c "sc.exe config $svc start= disabled >nul 2>&1"
    }

    Write-Host "[2/6] Running ToDesk silent uninstaller (if present)..." -ForegroundColor Cyan
    $tdUninst = "D:\Program Files\ToDesk\uninst.exe"
    if (Test-Path $tdUninst) {
        $p = Start-Process -FilePath $tdUninst -ArgumentList "/S" -PassThru
        if (-not $p.WaitForExit(15000)) {
            Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
        }
    }
    Get-Process -ErrorAction SilentlyContinue | Where-Object {
        $_.ProcessName -match 'ToDesk|Sunlogin|AweSun|Oray'
    } | Stop-Process -Force -ErrorAction SilentlyContinue

    Write-Host "[3/6] Removing virtual display, USB, HID & game controller devices/drivers..." -ForegroundColor Cyan
    Get-CimInstance Win32_PnPSignedDriver -ErrorAction SilentlyContinue | Where-Object {
        $_.DeviceName -match 'ToDesk|Todesk|Oray|Sunlogin|AweSun' -or $_.DriverProviderName -match 'YouQu|Oray|Sunlogin'
    } | ForEach-Object {
        Write-Host "  Removing device: $($_.DeviceName) [$($_.DeviceID)]"
        Disable-PnpDevice -InstanceId $_.DeviceID -Confirm:$false -ErrorAction SilentlyContinue
        cmd.exe /c "pnputil /remove-device `"$($_.DeviceID)`""
    }

    # Parse pnputil /enum-drivers to delete all matching driver store packages (e.g. tdidd, oray*)
    $enumOut = (pnputil /enum-drivers) -join "`n"
    $blocks = $enumOut -split "(?=(?m)^\s*Published Name:)"
    foreach ($blk in $blocks) {
        if ($blk -match 'Published Name:\s*(oem\d+\.inf)') {
            $oem = $Matches[1]
            if ($blk -match 'YouQu|Oray|ToDesk|Sunlogin|AweSun|tdidd|oray') {
                Write-Host "  Deleting driver package: $oem"
                cmd.exe /c "pnputil /delete-driver $oem /uninstall /force"
            }
        }
    }

    Write-Host "[4/6] Deleting Windows services and kernel driver registrations..." -ForegroundColor Cyan
    $allSvcs = @("ToDesk_Service", "SunloginService", "AweSunService", "OrayUSBVHCI", "OrayVGC", "orayvhid")
    Get-Service -ErrorAction SilentlyContinue | Where-Object { $_.Name -match 'ToDesk|Sunlogin|Oray|AweSun' } | ForEach-Object {
        $allSvcs += $_.Name
    }
    $allSvcs | Select-Object -Unique | ForEach-Object {
        cmd.exe /c "net stop $_ >nul 2>&1"
        cmd.exe /c "sc.exe delete $_ >nul 2>&1"
    }

    foreach ($sys in @("OrayUSBVHCI.sys", "OrayVGC.sys", "orayvhid.sys", "orayvhidkmdf.sys")) {
        $sp = Join-Path "$env:WINDIR\System32\drivers" $sys
        if (Test-Path $sp) {
            Remove-Item $sp -Force -ErrorAction SilentlyContinue
        }
    }

    Write-Host "[5/6] Cleaning Uninstall registry entries and startup items..." -ForegroundColor Cyan
    $uninstRoots = @(
        "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
        "HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall",
        "HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"
    )
    foreach ($root in $uninstRoots) {
        Get-ChildItem $root -ErrorAction SilentlyContinue | ForEach-Object {
            $props = Get-ItemProperty $_.PSPath -ErrorAction SilentlyContinue
            if ($props -and (
                $_.PSChildName -match 'ToDesk|Oray|Sunlogin|AweSun' -or
                $props.DisplayName -match 'ToDesk|Oray|Sunlogin|AweSun' -or
                ($props.DisplayName -and $props.DisplayName.Contains($sunCn)) -or
                $props.Publisher -match 'Oray|YouQu'
            )) {
                Write-Host "  Removing uninstall key: $($_.PSPath)"
                Remove-Item $_.PSPath -Recurse -Force -ErrorAction SilentlyContinue
            }
        }
    }

    foreach ($rk in @(
        "HKLM:\SOFTWARE\ToDesk",
        "HKLM:\SOFTWARE\WOW6432Node\ToDesk",
        "HKLM:\SOFTWARE\Oray",
        "HKLM:\SOFTWARE\WOW6432Node\Oray",
        "HKCU:\Software\ToDesk",
        "HKCU:\Software\Oray"
    )) {
        if (Test-Path $rk) {
            Remove-Item $rk -Recurse -Force -ErrorAction SilentlyContinue
        }
    }

    foreach ($runKey in @(
        "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run",
        "HKLM:\Software\Microsoft\Windows\CurrentVersion\Run",
        "HKLM:\Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run"
    )) {
        $rp = Get-ItemProperty $runKey -ErrorAction SilentlyContinue
        if ($rp) {
            $rp.PSObject.Properties | Where-Object { $_.Name -match 'ToDesk|Sunlogin|AweSun|Oray' -or "$($_.Value)" -match 'ToDesk|Sunlogin|AweSun|Oray|xiangrikui' } | ForEach-Object {
                Remove-ItemProperty -Path $runKey -Name $_.Name -ErrorAction SilentlyContinue
            }
        }
    }

    Write-Host "[6/6] Deleting installation directories, caches, and shortcuts..." -ForegroundColor Cyan
    $dirs = @(
        "D:\xiangrikui",
        "D:\Program Files\ToDesk",
        "C:\Program Files\ToDesk",
        "C:\Program Files (x86)\ToDesk",
        "C:\Program Files\Oray",
        "C:\Program Files (x86)\Oray",
        "C:\ProgramData\Oray",
        "C:\ProgramData\ToDesk",
        "$env:APPDATA\Oray",
        "$env:APPDATA\ToDesk",
        "$env:LOCALAPPDATA\ToDesk",
        "$env:LOCALAPPDATA\Oray"
    )
    foreach ($d in $dirs) {
        if (Test-Path $d) {
            Write-Host "  Deleting directory: $d"
            cmd.exe /c "rmdir /s /q `"$d`" >nul 2>&1"
            if (Test-Path $d) {
                Remove-Item $d -Recurse -Force -ErrorAction SilentlyContinue
            }
        }
    }

    foreach ($lnk in @(
        "$env:PUBLIC\Desktop\ToDesk.lnk",
        "$env:USERPROFILE\Desktop\ToDesk.lnk",
        "$env:PUBLIC\Desktop\${sunCn}远程控制.lnk",
        "$env:USERPROFILE\Desktop\${sunCn}远程控制.lnk",
        "$env:ProgramData\Microsoft\Windows\Start Menu\Programs\ToDesk",
        "$env:ProgramData\Microsoft\Windows\Start Menu\Programs\${sunCn}远程控制"
    )) {
        if (Test-Path $lnk) {
            Remove-Item $lnk -Recurse -Force -ErrorAction SilentlyContinue
        }
    }

    Write-Host "`n--- Remaining Display Drivers ---" -ForegroundColor Yellow
    Get-CimInstance Win32_PnPSignedDriver | Where-Object { $_.DeviceClass -eq 'DISPLAY' } | Select-Object DeviceName,DriverProviderName | Format-Table -AutoSize
    Write-Host "ToDesk & Sunlogin cleanup COMPLETE! (~750MB freed)" -ForegroundColor Green
}
catch {
    Write-Host "`n[ERROR] $($_.Exception.Message)" -ForegroundColor Red
}
finally {
    try { Stop-Transcript | Out-Null } catch {}
    Write-Host "`nLog saved to: $logFile" -ForegroundColor Gray
    Read-Host "Press Enter to close"
}
