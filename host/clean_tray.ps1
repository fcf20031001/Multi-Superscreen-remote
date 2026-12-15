# Clean dead ghost icons in Windows notification tray / overflow area without restarting Explorer
Add-Type @"
using System;
using System.Runtime.InteropServices;
using System.Threading;

public static class TraySweeper {
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr FindWindow(string cls, string title);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr childAfter, string cls, string title);

    [DllImport("user32.dll")]
    public static extern bool GetClientRect(IntPtr hWnd, out RECT r);

    [DllImport("user32.dll")]
    public static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    public static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    private const uint WM_MOUSEMOVE = 0x0200;
    private const int SW_HIDE = 0;
    private const int SW_SHOWNOACTIVATE = 4;

    private static int SweepRect(IntPtr tb, int minW, int minH) {
        if (tb == IntPtr.Zero) return 0;
        RECT r;
        GetClientRect(tb, out r);
        int w = Math.Max(r.Right - r.Left, minW);
        int h = Math.Max(r.Bottom - r.Top, minH);
        int count = 0;
        for (int y = 8; y < h; y += 14) {
            for (int x = 8; x < w; x += 14) {
                PostMessage(tb, WM_MOUSEMOVE, IntPtr.Zero, new IntPtr((y << 16) | (x & 0xFFFF)));
                count++;
            }
        }
        return count;
    }

    public static void CleanAll() {
        IntPtr tray = FindWindow("Shell_TrayWnd", null);
        IntPtr notify = FindWindowEx(tray, IntPtr.Zero, "TrayNotifyWnd", null);
        IntPtr sysPager = FindWindowEx(notify, IntPtr.Zero, "SysPager", null);
        IntPtr tb1 = FindWindowEx(sysPager, IntPtr.Zero, "ToolbarWindow32", null);
        SweepRect(tb1, 200, 40);

        IntPtr overflow = FindWindow("NotifyIconOverflowWindow", null);
        if (overflow != IntPtr.Zero) {
            bool wasVisible = IsWindowVisible(overflow);
            if (!wasVisible) {
                ShowWindow(overflow, SW_SHOWNOACTIVATE);
                Thread.Sleep(120);
            }
            IntPtr tb2 = FindWindowEx(overflow, IntPtr.Zero, "ToolbarWindow32", null);
            SweepRect(tb2, 480, 480);
            Thread.Sleep(120);
            if (!wasVisible) {
                ShowWindow(overflow, SW_HIDE);
            }
        }
    }
}
"@

Write-Host "正在扫描清理 Windows 托盘残留的已退出进程图标..." -ForegroundColor Cyan
[TraySweeper]::CleanAll()
Write-Host "托盘死图标已清理完成！`n" -ForegroundColor Green

Write-Host "--- 当前本机 Apollo 活跃进程（仅应有 2 个 sunshine.exe） ---" -ForegroundColor Yellow
Get-CimInstance Win32_Process | Where-Object { $_.Name -match 'sunshine|Apollo2Host' } |
    Select-Object ProcessId,SessionId,Name | Format-Table -AutoSize

Write-Host "--- 当前其他正在运行的远控程序 ---" -ForegroundColor Yellow
Get-Process GameViewer*,ToDesk*,Oray* -ErrorAction SilentlyContinue |
    Select-Object Id,ProcessName,@{N='MemMB';E={[math]::Round($_.WorkingSet64/1MB,1)}} | Format-Table -AutoSize

$ans = Read-Host "如果托盘里还有少量缓存图标，输入 R 可重启一次桌面任务栏(explorer.exe)彻底重置；直接回车退出"
if ($ans -match '^[Rr]$') {
    Stop-Process -Name explorer -Force -ErrorAction SilentlyContinue
    Start-Sleep -Seconds 2
    if (-not (Get-Process explorer -ErrorAction SilentlyContinue)) {
        Start-Process explorer.exe
    }
    Write-Host "桌面任务栏已刷新。" -ForegroundColor Green
    Start-Sleep -Seconds 1
}
