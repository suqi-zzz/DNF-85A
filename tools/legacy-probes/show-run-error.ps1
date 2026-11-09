$ErrorActionPreference = 'Continue'
$run = 'D:\网单\DNF\85A\DNF\Run'
$p = Start-Process -FilePath (Join-Path $run 'DNF.exe') -WorkingDirectory $run -PassThru
Write-Host "pid=$($p.Id)"
Start-Sleep -Seconds 8
$p.Refresh()
Write-Host "after 8s: exited=$($p.HasExited) title=$($p.MainWindowTitle) hwnd=$($p.MainWindowHandle)"
# 列出该进程所有顶层窗口
Add-Type @'
using System;
using System.Text;
using System.Runtime.InteropServices;
using System.Collections.Generic;
public class WinEnum {
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
    delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] static extern int GetWindowTextW(IntPtr hWnd, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hWnd);
    public static List<string> List(uint target) {
        var res = new List<string>();
        EnumWindows((h,l) => {
            uint pid; GetWindowThreadProcessId(h, out pid);
            if (pid == target) {
                var sb = new StringBuilder(512); GetWindowTextW(h, sb, 512);
                res.Add(h.ToString() + "|visible=" + IsWindowVisible(h) + "|" + sb.ToString());
            }
            return true;
        }, IntPtr.Zero);
        return res;
    }
}
'@
[WinEnum]::List([uint32]$p.Id) | ForEach-Object { Write-Host $_ }
Write-Host "READY FOR SCREENSHOT"
